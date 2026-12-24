package io.github.vignesh150606.bluespeaker.engine

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class TimelineTest {
    private val told = mutableListOf<Timeline?>()
    private val song = SongPosition(told::add)

    @Test
    fun `steady playing is told once`() {
        for (i in 0..20) song.heard(0, 1000L + i * 500 + i % 3 * 20, 200_000, 100, i * 500L)
        assertEquals(1, told.size)
        assertEquals(6000, told.last()!!.at(5000))
        assertEquals(200_000, told.last()!!.at(900_000))
        song.heard(0, 11_500, 200_000, 0, 10_500) // paused
        assertEquals(11_500, told.last()!!.at(99_000))
        song.heard(0, 60_000, 200_000, 0, 11_000) // moved on the laptop
        assertEquals(3, told.size)
        song.heard(0, 0, 0, 0, 11_500)
        assertNull(told.last())
    }

    @Test
    fun `a jump stays until the laptop has done it`() {
        song.jumpTo(5000, 0) // nothing to jump in
        assertEquals(0, song.number)
        song.heard(0, 1000, 200_000, 100, 0)
        song.jumpTo(90_000, 100)
        assertEquals(90_000L to 1, song.jump to song.number)
        song.heard(0, 1500, 200_000, 100, 500)
        assertEquals(90_400, told.last()!!.at(500))
        song.jumpTo(500_000, 600) // the newest one wins
        song.heard(1, 90_900, 200_000, 100, 1000)
        assertEquals(200_000L to 2, song.jump to song.number)
        song.heard(2, 200_000, 200_000, 100, 1100)
        assertNull(song.jump)
        assertEquals(3, told.size)
    }
}
