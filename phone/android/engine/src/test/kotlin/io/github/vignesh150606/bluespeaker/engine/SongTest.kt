package io.github.vignesh150606.bluespeaker.engine

import kotlin.random.Random
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertSame
import kotlin.test.assertTrue

class SongTest {
    private val asks = mutableListOf<ByteArray>()
    private val told = mutableListOf<Song?>()
    private val fetch = SongFetch(asks::add, told::add)

    private fun text(s: String) = s.toByteArray().let { byteArrayOf(0, it.size.toByte()) + it }
    private fun pieces(title: String, cover: ByteArray) = (text(title) + text("Artist") + cover).asList().chunked(1000).map { it.toByteArray() }

    /** Answers like the laptop, losing some packets both ways. Returns how long it took in ms. */
    private fun deliver(song: Int, pieces: List<ByteArray>, loss: Double = 0.0, from: Long = 0): Long {
        val random = Random(3)
        var now = from
        while (now < from + 20_000) {
            asks.clear()
            fetch.work(now)
            now += 5
            val ask = asks.singleOrNull()
            if (ask == null) {
                if (told.lastOrNull()?.cover != null) return now - from
                continue
            }
            assertTrue(ask.size <= 9)
            if (random.nextDouble() < loss) continue
            for (i in ask.drop(1).shuffled(random)) if (random.nextDouble() >= loss) {
                fetch.piece(byteArrayOf(song.toByte(), i, pieces.size.toByte()) + pieces[i.toInt() and 0xff])
            }
        }
        return now - from
    }

    @Test
    fun `a cover arrives whole although packets are lost`() {
        val cover = Random(1).nextBytes(200_000)
        fetch.announced(7)
        val ms = deliver(7, pieces("Title", cover), loss = 0.1)
        assertNull(told.first()!!.cover) // the title does not wait for the cover
        assertEquals(2, told.size)
        assertEquals("Title", told.last()!!.title)
        assertEquals("Artist", told.last()!!.artist)
        assertContentEquals(cover, told.last()!!.cover)
        assertTrue(ms < 8000, "took $ms ms")
    }

    @Test
    fun `only a different song drops the cover`() {
        val cover = Random(1).nextBytes(5000)
        fetch.announced(1)
        deliver(1, pieces("One", cover))
        val first = told.last()!!.cover
        fetch.announced(2)
        fetch.work(100)
        val better = pieces("One", Random(2).nextBytes(5000))
        fetch.piece(byteArrayOf(2, 0, better.size.toByte()) + better[0])
        assertSame(first, told.last()!!.cover)
        fetch.announced(3)
        fetch.piece(byteArrayOf(2, 1, better.size.toByte()) + better[1]) // too late
        val other = pieces("Two", Random(2).nextBytes(5000))
        fetch.piece(byteArrayOf(3, 0, other.size.toByte()) + other[0])
        assertEquals("Two", told.last()!!.title)
        assertNull(told.last()!!.cover)
        fetch.announced(0)
        assertNull(told.last())
    }

    @Test
    fun `broken pieces do no harm`() {
        fetch.announced(1)
        for (body in listOf(byteArrayOf(), byteArrayOf(1, 0), byteArrayOf(1, 0, 0), byteArrayOf(1, 0, 1), byteArrayOf(1, 5, 5), byteArrayOf(1, 0, 1, 0, 99, 1))) fetch.piece(body)
        assertTrue(told.isEmpty())
    }
}
