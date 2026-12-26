package io.github.vignesh150606.bluespeaker.engine

import java.net.ConnectException
import java.net.InetAddress
import java.net.NoRouteToHostException
import java.net.SocketTimeoutException
import kotlin.test.*

class ClueTest {
    private fun ip(text: String) = InetAddress.getByName(text)

    private class Around(val links: List<LocalLink>, val answers: Map<String, Presence> = emptyMap()) : Surroundings {
        val knocked = ArrayList<String>()
        override fun links() = links
        override fun knock(target: InetAddress, port: Int): Presence {
            knocked += target.hostAddress
            return answers[target.hostAddress] ?: Presence.ABSENT
        }
    }

    private val home = LocalLink(ip("192.168.1.20"), 24)
    private val laptop = listOf(ip("192.168.1.7"), ip("172.22.240.1")) // the second is a virtual one

    private fun clue(around: Around, heard: Boolean = false, listening: Boolean = true) = findClue(heard, listening, laptop, 47801, around)

    @Test fun eachCauseIsTold() {
        assertEquals(Clue.NO_NETWORK, clue(Around(emptyList())))
        assertEquals(Clue.OTHER_NETWORK, clue(Around(listOf(LocalLink(ip("10.0.0.5"), 24)))))
        assertEquals(Clue.APP_CLOSED, clue(Around(listOf(home), mapOf("192.168.1.7" to Presence.PRESENT))))
        assertEquals(Clue.NOT_HERE, clue(Around(listOf(home))))
        assertEquals(Clue.BLOCKED, clue(Around(listOf(home)), heard = true))
    }

    @Test fun staysSilentWhenUnsure() {
        assertNull(clue(Around(listOf(home), mapOf("192.168.1.7" to Presence.UNKNOWN))))
        assertNull(clue(Around(listOf(home), mapOf("192.168.1.7" to Presence.PRESENT)), listening = false))
    }

    @Test fun knocksOnlyInItsOwnNetwork() {
        val around = Around(listOf(home))
        clue(around)
        assertEquals(listOf("192.168.1.7"), around.knocked)
    }

    @Test fun networksThatDoNotEndAtAByte() {
        val link = LocalLink(ip("172.16.5.9"), 20)
        assertTrue(link.reaches(ip("172.16.15.200")))
        assertFalse(link.reaches(ip("172.16.16.1")))
        assertFalse(link.reaches(ip("::1")))
    }

    @Test fun failuresAreUnderstood() {
        assertEquals(Presence.PRESENT, presenceAfter(SocketTimeoutException("connect timed out")))
        assertEquals(Presence.PRESENT, presenceAfter(ConnectException("failed to connect: isConnected failed: ECONNREFUSED (Connection refused)")))
        assertEquals(Presence.ABSENT, presenceAfter(NoRouteToHostException("Host unreachable")))
        assertEquals(Presence.ABSENT, presenceAfter(ConnectException("failed").apply { initCause(Exception("isConnected failed: EHOSTUNREACH (No route to host)")) }))
        assertEquals(Presence.UNKNOWN, presenceAfter(ConnectException("ENETUNREACH (Network is unreachable)")))
    }

    /** A real client that looks for a laptop which is not there. */
    @Test fun aSearchTellsTheClueWhileItGoesOn() {
        val told = java.util.concurrent.LinkedBlockingQueue<Clue>()
        val listener = object : SpeakerListener {
            override fun onSearching(again: Boolean) {}
            override fun onConnected(laptopName: String, address: java.net.InetSocketAddress) {}
            override fun onWaiting() {}
            override fun onStopped(reason: StopReason) {}
            override fun onButtonsWork(work: Boolean) {}
            override fun onPart(part: Part, together: Boolean) {}
            override fun onPlayer(player: Player?) {}
            override fun onSong(song: Song?) {}
            override fun onTimeline(timeline: Timeline?) {}
            override fun onClue(clue: Clue?) { clue?.let(told::add) }
        }
        val volume = object : PhoneVolume { override fun get() = 50; override fun set(percent: Int) {} }
        val laptop = Laptop(ByteArray(16), ByteArray(32), "laptop", listOf("127.0.0.1"), 9)
        val client = SpeakerClient(laptop, ByteArray(16), "phone", Playout(Mode.VIDEO), listener, volume, around = Around(emptyList()), clueAfterMs = 300)
        val thread = kotlin.concurrent.thread { client.run() }
        assertEquals(Clue.NO_NETWORK, told.poll(5, java.util.concurrent.TimeUnit.SECONDS))
        client.stop()
        thread.join(5000)
        assertFalse(thread.isAlive)
    }
}
