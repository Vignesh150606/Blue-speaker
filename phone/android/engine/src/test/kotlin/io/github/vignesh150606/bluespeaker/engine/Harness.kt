package io.github.vignesh150606.bluespeaker.engine

import java.io.File
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetSocketAddress
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.concurrent.thread
import kotlin.random.Random

/** Loses a share of incoming packets, to imitate bad Wi-Fi. */
private class LossySocket(private val loss: Double) : DatagramSocket(null as java.net.SocketAddress?) {
    private val random = Random(7)
    override fun receive(p: DatagramPacket) {
        do super.receive(p) while (random.nextDouble() < loss)
    }
}

/** The connection check with this computer's networks instead of a phone's. */
private object ThisComputer : Surroundings {
    override fun links() = java.net.NetworkInterface.getNetworkInterfaces().toList().filter { it.isUp && !it.isLoopback }.flatMap { it.interfaceAddresses }
        .filter { it.address is java.net.Inet4Address && it.broadcast != null }.map { LocalLink(it.address, it.networkPrefixLength.toInt()) }

    override fun knock(target: java.net.InetAddress, port: Int): Presence = try {
        java.net.Socket().use { it.connect(InetSocketAddress(target, port), KNOCK_MS) }
        Presence.PRESENT
    } catch (failure: java.io.IOException) {
        presenceAfter(failure)
    }
}

/**
 * Plays from a real laptop program into a WAV file.
 * Add jump only for a pretend player.
 * Arguments: file holding the pairing code, wav, seconds, loss, clock ppm. Then any of: wait, press,
 * id=<number>, clock=<ms its clock is ahead>, out=<ms from sound to ear>.
 */
fun main(args: Array<String>) {
    val code = (PairingCode.parse(File(args[0]).readText()) as PairingCode.Valid).code
    val seconds = args[2].toInt()
    val loss = args[3].toDouble()
    val ppm = args[4].toDouble()
    fun option(name: String, otherwise: Long) = args.firstOrNull { it.startsWith("$name=") }?.substringAfter("=")?.toLong() ?: otherwise
    val id = option("id", 5)
    val ahead = option("clock", 0) * 1000
    val outputUs = option("out", 50) * 1000
    val playout = Playout(Mode.VIDEO)
    val listener = object : SpeakerListener {
        val begin = System.nanoTime()
        fun say(text: String) = println("[%.2f s] %s".format((System.nanoTime() - begin) / 1e9, text))
        override fun onSearching(again: Boolean) = say("searching again=$again")
        override fun onConnected(laptopName: String, address: InetSocketAddress) = say("connected to $laptopName at $address")
        override fun onButtonsWork(work: Boolean) = say("buttons work: $work")
        override fun onPart(part: Part, together: Boolean) = say("part: $part together=$together")
        override fun onClue(clue: Clue?) = say("clue: $clue")
        override fun onPlayer(player: Player?) = say("player: $player")
        override fun onSong(song: Song?) = say("song: ${song?.title}, ${song?.artist}, cover ${song?.cover?.size} bytes").also {
            song?.cover?.let { File(args[1] + ".jpg").writeBytes(it) }
        }
        override fun onTimeline(timeline: Timeline?) = say("timeline: $timeline")
        override fun onWaiting() = say("waiting")
        override fun onStopped(reason: StopReason) = say("stopped: $reason")
    }
    val volume = object : PhoneVolume {
        @Volatile var percent = 47
        override fun get() = percent
        override fun set(percent: Int) { this.percent = percent; listener.say("volume set to $percent") }
    }
    val laptop = Laptop(code.laptopId, code.secret, "laptop", code.addresses, code.port)
    val client = SpeakerClient(laptop, ByteArray(16) { id.toByte() }, if (id == 5L) "Test harness" else "Test phone $id", playout, listener, volume, openSocket = {
        LossySocket(loss).apply { reuseAddress = true; receiveBufferSize = 512 * 1024; bind(InetSocketAddress(if ("check" in args) Protocol.BEACON_PORT else 0)) }
    }, around = if ("check" in args) ThisComputer else null, waits = { "wait" in args }, clock = { System.nanoTime() / 1000 + ahead })
    val network = thread { client.run() }

    val out = ByteBuffer.allocate(44 + seconds * 192000).order(ByteOrder.LITTLE_ENDIAN)
    out.put("RIFF".toByteArray()).putInt(36 + seconds * 192000).put("WAVEfmt ".toByteArray()).putInt(16).putShort(1).putShort(2)
        .putInt(48000).putInt(192000).putShort(4).putShort(16).put("data".toByteArray()).putInt(seconds * 192000)
    val chunk = ShortArray(Protocol.SAMPLES_PER_PACKET)
    val begin = System.nanoTime()
    println("start " + System.currentTimeMillis())
    println("first sample heard at ${begin / 1000 + outputUs} us")
    for (step in 0 until seconds * 200) {
        // Only on request: these reach whatever the laptop is really playing.
        if (step == 500 && "press" in args) MediaButton.entries.forEach { repeat(2) { _ -> client.press(it) } }
        // Also only on request: in the real app a jump moves what the laptop plays.
        if (step == 800 && "jump" in args) client.jump(100_000)
        if (step == seconds * 150) { volume.percent = 20; listener.say("phone buttons: volume 20") }
        val due = begin + (step * 5_000_000L / (1 + ppm / 1e6)).toLong()
        while (true) {
            val wait = due - System.nanoTime()
            if (wait <= 0) break
            Thread.sleep(wait / 1_000_000, (wait % 1_000_000).toInt())
        }
        playout.read(chunk, System.nanoTime() / 1000 + ahead, due / 1000 + outputUs + ahead)
        for (s in chunk) out.putShort(s)
        if (step % 1000 == 999) listener.say("buffered ${playout.bufferedMs} ms, target ${playout.targetMs}, lost ${playout.lost}, interruptions ${playout.interruptions}, round trip ${client.roundTripMs} ms")
    }
    client.stop()
    network.join(2000)
    File(args[1]).writeBytes(out.array())
}
