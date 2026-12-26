package io.github.vignesh150606.bluespeaker.engine

import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.SocketTimeoutException
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.security.SecureRandom
import java.util.concurrent.ConcurrentLinkedQueue
import java.util.concurrent.CountDownLatch
import java.util.concurrent.atomic.AtomicLong

/** A laptop this phone has paired with. */
class Laptop(val id: ByteArray, val secret: ByteArray, val name: String, val addresses: List<String>, val port: Int)

enum class StopReason { LAPTOP_QUIT, LAPTOP_DISCONNECTED, ANOTHER_PHONE, REMOVED, UNKNOWN_KEY, LAPTOP_IS_NEWER, LAPTOP_IS_OLDER, NOT_FOUND }

/** Buttons that control what the laptop plays. */
enum class MediaButton(val code: Int) { PLAY_PAUSE(1), NEXT(2), PREVIOUS(3) }

/** What this phone plays: everything, or one side while two phones play together. */
enum class Part { BOTH, LEFT, RIGHT }

interface SpeakerListener {
    /** Looking for the laptop. [again] is true if it was connected a moment ago. */
    fun onSearching(again: Boolean)
    fun onConnected(laptopName: String, address: InetSocketAddress)
    /** The laptop is gone. Watching for it, using little battery, until it is back. */
    fun onWaiting()
    fun onStopped(reason: StopReason)
    /** Whether the laptop app is new enough to follow [SpeakerClient.press]. */
    fun onButtonsWork(work: Boolean)
    /** Which side to play, and whether other phones play at the same time. */
    fun onPart(part: Part, together: Boolean)
    /** What the laptop's player does, or null if the laptop does not know. */
    fun onPlayer(player: Player?)
    /** What the laptop plays, or null if its player does not say. Comes again when the cover is there. */
    fun onSong(song: Song?)
    /** Where the song is, or null if its player does not say. Comes again only when counting on would be wrong. */
    fun onTimeline(timeline: Timeline?)
    /** Why the search takes so long, or null if there is no telling. Only comes while searching or waiting. */
    fun onClue(clue: Clue?)
}

/** What the laptop's player is doing, and which buttons it follows right now. */
data class Player(val playing: Boolean, val hasNext: Boolean, val hasPrevious: Boolean, val canSeek: Boolean = false) {
    companion object {
        /** Reads the byte in STATUS. */
        fun of(flags: Int): Player? = if (flags and 1 == 0) null else Player(flags and 2 != 0, flags and 4 != 0, flags and 8 != 0, flags and 16 != 0)
    }
}

/** The phone's volume: 0 to 100 is what Android offers, up to 200 is extra loudness on top. */
interface PhoneVolume {
    fun get(): Int
    fun set(percent: Int)
}

/** Finds a paired laptop, connects, and keeps [playout] supplied until told to stop. */
class SpeakerClient(
    private val laptop: Laptop,
    private val phoneId: ByteArray,
    private val phoneName: String,
    private val playout: Playout,
    private val listener: SpeakerListener,
    private val volume: PhoneVolume,
    /** Opens a socket that can reach the given addresses. Android may need to pick the right network. */
    private val openSocket: (List<InetAddress>) -> DatagramSocket = Companion::openLocalSocket,
    private val giveUpAfterMs: Long = 60_000,
    /** Whether to wait for a laptop that quit or cannot be found, instead of stopping. */
    private val waits: () -> Boolean = { false },
    /** Microseconds, by the same clock that tells [Playout.read] when sound is heard. */
    private val clock: () -> Long = { System.nanoTime() / 1000 },
    /** For finding out why there is no laptop. Without it there are no clues. */
    private val around: Surroundings? = null,
    private val clueAfterMs: Long = 5000,
) {
    private val random = SecureRandom()
    private val keyId = Protocol.keyId(laptop.secret)
    private val helloKey = Protocol.derive(laptop.secret, ByteArray(0), "hello")
    private val welcomeKey = Protocol.derive(laptop.secret, ByteArray(0), "welcome")
    private val buffer = ByteArray(2048)
    private val targets = LinkedHashSet<InetSocketAddress>().apply {
        laptop.addresses.forEach { add(InetSocketAddress(InetAddress.getByName(it), laptop.port)) }
    }
    private val finished = CountDownLatch(1)
    @Volatile private var stopped = false
    @Volatile var roundTripMs = -1; private set

    private val presses = ConcurrentLinkedQueue<MediaButton>()

    /** Presses a button on the laptop. */
    fun press(button: MediaButton) {
        if (presses.size < 5) presses += button
    }

    private val jumpTo = AtomicLong(-1)

    /** Goes on from another position in the song. Only the newest one counts. */
    fun jump(positionMs: Long) = jumpTo.set(positionMs.coerceAtLeast(0))

    fun stop() {
        stopped = true
    }

    /** Waits for [run] to return, so that only one connection feeds the playout at a time. */
    fun join() = finished.await()

    /** Runs until [stop] is called or the connection ends for good. */
    fun run() {
        try {
            keepConnected()
        } finally {
            finished.countDown()
        }
    }

    private fun keepConnected() {
        var again = false
        var waiting = false
        while (!stopped) {
            if (!waiting) listener.onSearching(again)
            val session = connect(waiting)
            if (stopped) {
                session?.socket?.close()
                return
            }
            val reason = if (session == null) failure else play(session)
            again = true
            waiting = (reason == StopReason.LAPTOP_QUIT || reason == StopReason.NOT_FOUND) && waits()
            if (waiting) {
                listener.onWaiting()
            } else if (reason != null) {
                listener.onStopped(reason)
                return
            }
        }
    }

    /** Returns why it ended for good, or null if the laptop is worth looking for again. */
    private fun play(session: Session): StopReason? {
        listener.onConnected(session.laptopName, session.address)
        listener.onButtonsWork(false)
        listener.onPart(Part.BOTH, false)
        listener.onPlayer(null)
        listener.onSong(null)
        listener.onTimeline(null)
        return try {
            session.play()
        } catch (_: IOException) {
            null // The network changed under us. Look again.
        } finally {
            session.socket.close()
        }
    }

    // ---- Finding the laptop ----

    private var failure = StopReason.NOT_FOUND

    /** Looks for the reason beside one search, so that the search itself never has to wait. */
    private inner class Detective(private val patient: Boolean) {
        @Volatile var beacons = 0
        @Volatile var listening = false
        @Volatile private var over = false
        private val thread = around?.let { around ->
            kotlin.concurrent.thread(isDaemon = true, name = "clues") {
                try {
                    Thread.sleep(clueAfterMs)
                    while (!over) {
                        val near = synchronized(targets) { targets.map { it.address } }
                        val clue = findClue(beacons > 2, listening, near, laptop.port, around)
                        if (over) break
                        listener.onClue(clue)
                        Thread.sleep(if (patient) 60_000 else 8000) // waiting has to go easy on the battery
                    }
                } catch (_: InterruptedException) {
                    // The search ended.
                }
            }
        }

        fun stop() {
            over = true
            thread?.interrupt()
        }
    }

    /** Returns null after giving up, with the reason in [failure]. While [patient] it never gives up. */
    private fun connect(patient: Boolean): Session? {
        val detective = Detective(patient)
        try {
            return search(patient, detective)
        } finally {
            detective.stop()
        }
    }

    private fun search(patient: Boolean, detective: Detective): Session? {
        val startedAt = now()
        var unknownSince = 0L
        while (!stopped) {
            // A fresh socket now and then, in case the phone joined another network meanwhile.
            val socket = try {
                openSocket(targets.map { it.address })
            } catch (_: IOException) {
                Thread.sleep(if (patient) 5000 else 500)
                if (!patient && now() - startedAt > giveUpAfterMs) break
                continue
            }
            var keep = false
            detective.listening = socket.localPort == Protocol.BEACON_PORT
            try {
                socket.soTimeout = if (patient) 1000 else 50
                val phoneNonce = ByteArray(16).also(random::nextBytes)
                val body = Protocol.helloBody(phoneNonce, phoneId, phoneName)
                val hello = Protocol.sealSetup(Protocol.HELLO, keyId, helloKey, ByteArray(12).also(random::nextBytes), body)
                val roundEnds = now() + if (patient) 15_000 else 4000
                // A laptop app that is just closing would still answer.
                var nextHello = if (patient) now() + 2000 else 0L

                while (!stopped && now() < roundEnds) {
                    if (now() >= nextHello) {
                        nextHello = now() + if (patient) 5000 else 300
                        for (target in targets) send(socket, hello, target)
                    }
                    val (packet, from) = receive(socket) ?: continue
                    when (Protocol.setupType(packet)) {
                        Protocol.BEACON -> if (packet.size == 22 && packet.copyOfRange(6, 22).contentEquals(laptop.id)) {
                            // Answering a beacon at once is what gets through the laptop's firewall.
                            synchronized(targets) { targets.add(from) }
                            detective.beacons++
                            send(socket, hello, from)
                        }
                        Protocol.WELCOME -> {
                            val welcome = Protocol.openSetup(packet, welcomeKey)?.let(Protocol::readWelcome) ?: continue
                            if (!welcome.phoneNonce.contentEquals(phoneNonce)) continue
                            keep = true
                            return Session(socket, from, welcome)
                        }
                        Protocol.UNKNOWN_KEY -> {
                            // Anyone could send this, so believe it only if nothing better arrives.
                            if (unknownSince == 0L) unknownSince = now()
                            if (now() - unknownSince > 3000) return fail(StopReason.UNKNOWN_KEY)
                        }
                        Protocol.WRONG_VERSION -> return fail(
                            if (packet[4] > Protocol.VERSION) StopReason.LAPTOP_IS_NEWER else StopReason.LAPTOP_IS_OLDER,
                        )
                    }
                }
            } catch (_: IOException) {
                Thread.sleep(if (patient) 5000 else 200) // the network dropped: try again with a new socket
            } finally {
                if (!keep) socket.close()
            }
            if (!patient && now() - startedAt > giveUpAfterMs) break
        }
        return fail(StopReason.NOT_FOUND)
    }

    private fun fail(reason: StopReason): Session? {
        failure = reason
        return null
    }

    // ---- Playing ----

    private inner class Session(val socket: DatagramSocket, val address: InetSocketAddress, welcome: Protocol.Welcome) {
        val laptopName = welcome.name
        private val salt = welcome.phoneNonce + welcome.laptopNonce
        private val incoming = PacketCipher(welcome.sessionId, Protocol.derive(laptop.secret, salt, "laptop to phone"))
        private val outgoing = PacketCipher(welcome.sessionId, Protocol.derive(laptop.secret, salt, "phone to laptop"))
        private var pings = 0L
        private var resends = 0L
        private var byes = 0L
        private var wants = 0L
        private val position = SongPosition(listener::onTimeline)
        private val song = SongFetch({ send(socket, outgoing.seal(Protocol.WANT_SONG, wants++, it), address) }, listener::onSong)
        private var lastStatus = -1L
        /** The last volume request from the laptop that was followed. 0 means none yet. */
        private var volumeRequest = 0
        private var pressNumber = 0
        /** The press the laptop has not confirmed yet. */
        private var pressed: MediaButton? = null
        private var buttonsWork = false
        private val shared = SharedClock()
        private var part = Part.BOTH
        private var together = false
        private var player: Player? = null

        /** Returns why the laptop ended the session, or null if the connection was lost or [stop] was called. */
        fun play(): StopReason? {
            playout.reset()
            socket.soTimeout = 10
            var lastHeard = now()
            var nextPing = 0L
            presses.clear()
            jumpTo.set(-1)
            while (!stopped) {
                val time = now()
                if (pressed == null && buttonsWork) {
                    pressed = presses.poll()?.also {
                        pressNumber = pressNumber % 255 + 1
                        nextPing = 0
                    }
                }
                val to = jumpTo.getAndSet(-1)
                if (to >= 0) {
                    position.jumpTo(to, time)
                    nextPing = 0
                }
                if (time >= nextPing) {
                    nextPing = time + when {
                        pings < 10 -> 50 // a quick start, so that the clocks agree before the first sound
                        pressed != null || position.jump != null -> 100
                        playout.due != null -> 250
                        else -> 500
                    }
                    val body = ByteBuffer.allocate(21).putLong(clock()).putShort(playout.bufferedMs.coerceIn(0, 65535).toShort())
                        .put(volume.get().toByte()).put(volumeRequest.toByte())
                        .put(pressNumber.toByte()).put((pressed?.code ?: 0).toByte())
                        .putShort(playout.neededMs.toShort())
                        .put(position.number.toByte()).putInt((position.jump ?: 0).toInt())
                    send(socket, outgoing.seal(Protocol.PING, pings++, body.array()), address)
                }
                val lost = playout.missing(time)
                if (lost.isNotEmpty()) requestAgain(lost)
                song.work(time)
                if (time - lastHeard > 3000) return null

                val (packet, _) = receive(socket) ?: continue
                val opened = incoming.open(packet) ?: continue
                lastHeard = now()
                when (opened.type) {
                    Protocol.AUDIO -> onAudio(opened)
                    Protocol.STATUS -> onStatus(opened)
                    Protocol.SONG_PIECE -> song.piece(opened.body)
                    Protocol.BYE -> return when (opened.body.firstOrNull()?.toInt()) {
                        2 -> StopReason.ANOTHER_PHONE
                        3 -> StopReason.REMOVED
                        4 -> StopReason.LAPTOP_DISCONNECTED
                        else -> StopReason.LAPTOP_QUIT
                    }
                }
            }
            repeat(3) { send(socket, outgoing.seal(Protocol.PHONE_BYE, byes++, ByteArray(0)), address) }
            return null
        }

        private fun onAudio(packet: PacketCipher.Opened) {
            val samples = ShortArray(packet.body.size / 2)
            if (samples.isNotEmpty() && samples.size != Protocol.SAMPLES_PER_PACKET) return
            ByteBuffer.wrap(packet.body).order(ByteOrder.LITTLE_ENDIAN).asShortBuffer().get(samples)
            playout.put(packet.counter, samples)
        }

        private fun onStatus(packet: PacketCipher.Opened) {
            if (packet.counter <= lastStatus || packet.body.size < 17) return
            lastStatus = packet.counter
            val body = ByteBuffer.wrap(packet.body)
            playout.status(body.long, body.get().toInt() == 1)
            val pingTime = body.long
            val received = clock()
            if (pingTime != 0L) roundTripMs = ((received - pingTime) / 1000).toInt()
            if (body.remaining() < 2) return // an older laptop app
            val request = body.get().toInt() and 0xff
            val percent = body.get().toInt() and 0xff
            if (request != 0 && request != volumeRequest) {
                volume.set(percent.coerceAtMost(200))
                volumeRequest = request
            }
            if (body.remaining() < 1) return
            if (body.get().toInt() and 0xff == pressNumber) pressed = null
            if (!buttonsWork) {
                buttonsWork = true
                listener.onButtonsWork(true)
            }
            if (body.remaining() < 21) return
            val nowPart = Part.entries.getOrElse(body.get().toInt()) { Part.BOTH }
            val held = body.int.toLong() and 0xffffffffL
            val answered = body.long
            val due = body.long
            if (pingTime != 0L) shared.add(pingTime, received, answered, held)
            playout.due = shared.offset?.takeIf { due != 0L }?.let { due - it.toLong() }
            if (nowPart != part || (due != 0L) != together) {
                part = nowPart
                together = due != 0L
                listener.onPart(part, together)
            }
            if (body.remaining() < 1) return
            val nowPlayer = Player.of(body.get().toInt())
            if (nowPlayer != player) {
                player = nowPlayer
                listener.onPlayer(player)
            }
            if (body.remaining() < 1) return
            song.announced(body.get().toInt() and 0xff)
            if (body.remaining() < 11) return
            val unsigned = { body.int.toLong() and 0xffffffffL }
            position.heard(body.get().toInt() and 0xff, unsigned(), unsigned(), body.short.toInt() and 0xffff, now())
        }

        private fun requestAgain(lost: List<Long>) {
            val body = ByteBuffer.allocate(32 * 9)
            var i = 0
            while (i < lost.size && body.hasRemaining()) {
                var count = 1
                while (i + count < lost.size && count < 255 && lost[i + count] == lost[i] + count) count++
                body.putLong(lost[i]).put(count.toByte())
                i += count
            }
            send(socket, outgoing.seal(Protocol.RESEND, resends++, body.array().copyOf(body.position())), address)
        }
    }

    // ---- Sockets ----

    private fun send(socket: DatagramSocket, packet: ByteArray, to: InetSocketAddress) {
        try {
            socket.send(DatagramPacket(packet, packet.size, to))
        } catch (_: IOException) {
            // One address may be unreachable while another works. Everything here is repeated.
        }
    }

    private fun receive(socket: DatagramSocket): Pair<ByteArray, InetSocketAddress>? {
        val packet = DatagramPacket(buffer, buffer.size)
        return try {
            socket.receive(packet)
            buffer.copyOf(packet.length) to InetSocketAddress(packet.address, packet.port)
        } catch (_: SocketTimeoutException) {
            null
        }
    }

    companion object {
        private fun now() = System.nanoTime() / 1_000_000

        /** Listens on the beacon port if it is free. Any other port can still connect directly. */
        fun openLocalSocket(@Suppress("UNUSED_PARAMETER") targets: List<InetAddress>): DatagramSocket {
            val socket = DatagramSocket(null)
            socket.reuseAddress = true
            socket.receiveBufferSize = 512 * 1024
            try {
                socket.bind(InetSocketAddress(Protocol.BEACON_PORT))
            } catch (_: IOException) {
                socket.bind(InetSocketAddress(0))
            }
            return socket
        }
    }
}
