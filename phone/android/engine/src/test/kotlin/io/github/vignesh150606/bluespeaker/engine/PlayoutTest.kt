package io.github.vignesh150606.bluespeaker.engine

import kotlin.math.*
import kotlin.random.Random
import kotlin.test.*

class PlayoutTest {
    private val hz = 440.0
    private fun tone(counter: Long, freq: Double = hz) = ShortArray(Protocol.SAMPLES_PER_PACKET) {
        (8000 * sin(2 * PI * freq * (counter * 240 + it / 2) / 48000)).roundToInt().toShort()
    }

    /**
     * Plays [seconds] of tone. The laptop sends two packets every 10 ms by its clock, which runs
     * [ppm] millionths fast. [arrival] turns a send time in ms into an arrival time, or null if lost.
     */
    private fun simulate(playout: Playout, seconds: Int, ppm: Double = 0.0, freq: Double = hz, arrival: (Long, Double) -> Double?): ShortArray {
        class Event(val at: Double, val counter: Long)
        val total = (seconds + 1) * 200L // spare packets, since a fast laptop sends more than the phone plays
        val events = (0 until total).mapNotNull { c ->
            val sent = (c / 2) * 10.0 / (1 + ppm / 1e6)
            arrival(c, sent)?.let { Event(it, c) }
        }.sortedBy { it.at }
        val out = ShortArray(seconds * 48000 * 2)
        val chunk = ShortArray(Protocol.SAMPLES_PER_PACKET)
        var e = 0
        for (step in 0 until seconds * 200) {
            val now = step * 5.0
            while (e < events.size && events[e].at <= now) playout.put(events[e].counter, tone(events[e++].counter, freq))
            playout.read(chunk)
            chunk.copyInto(out, step * chunk.size)
        }
        return out
    }

    /** The largest step between neighbouring samples. A click is much larger than the tone's own slope. */
    private fun steepest(out: ShortArray) = (2 until out.size).maxOf { abs(out[it] - out[it - 2]) }
    private val slope = 2 * PI * hz / 48000 * 8000

    @Test fun cleanNetworkIsPerfect() {
        val p = Playout()
        val out = simulate(p, 10) { _, t -> t + 3 }
        assertEquals(0, p.lost + p.interruptions)
        assertTrue(steepest(out) < slope * 1.1, "steepest ${steepest(out)}")
        assertTrue(p.bufferedMs in 45..75, "buffered ${p.bufferedMs}")
    }

    @Test fun clockDriftNeverInterrupts() {
        for (ppm in listOf(-300.0, 300.0)) {
            val p = Playout()
            val out = simulate(p, 600, ppm) { _, t -> t + 3 }
            assertEquals(0, p.interruptions, "ppm $ppm")
            assertEquals(0, p.lost)
            assertTrue(p.bufferedMs in 45..75, "ppm $ppm buffered ${p.bufferedMs}")
            assertTrue(steepest(out) < slope * 1.1)
        }
    }

    @Test fun lostPacketsAreHiddenWithoutClicks() {
        val random = Random(1)
        val p = Playout()
        val out = simulate(p, 30) { _, t -> if (random.nextDouble() < 0.02) null else t + 3 }
        assertTrue(p.lost in 80..160, "lost ${p.lost}")
        assertEquals(0, p.interruptions)
        assertTrue(steepest(out) < slope * 8, "steepest ${steepest(out)} slope $slope")
    }

    @Test fun jitterWithinTheBufferIsHarmless() {
        val random = Random(2)
        val p = Playout()
        simulate(p, 60) { _, t -> t + random.nextDouble() * 35 }
        assertEquals(0, p.interruptions)
        assertEquals(0, p.lost)
    }

    @Test fun adaptsToWorseNetworkThenStopsInterrupting() {
        val random = Random(3)
        val p = Playout()
        fun late(t: Double) = t + if ((t / 500).toInt() % 2 == 1 && t % 500 < 100) 100 - t % 500 + random.nextDouble() else 2.0
        simulate(p, 20) { _, t -> late(t) }
        val early = p.interruptions
        assertTrue(early in 1..8, "early $early")
        assertTrue(p.targetMs > 60)
    }

    @Test fun recoversDelayAfterLongStall() {
        val p = Playout()
        // Nothing arrives for a second, then everything at once.
        simulate(p, 10) { _, t -> if (t in 4000.0..5000.0) 5000.0 else t + 3 }
        assertEquals(1, p.interruptions)
        assertTrue(p.bufferedMs < 110, "buffered ${p.bufferedMs}")
    }

    @Test fun shortSoundPlaysAndPausesAreNotInterruptions() {
        val p = Playout()
        val chunk = ShortArray(Protocol.SAMPLES_PER_PACKET)
        var counter = 0L
        repeat(5) {
            // A 20 ms blip, shorter than the 60 ms buffer.
            repeat(4) { p.put(counter, tone(counter)); counter++ }
            var heard = 0
            repeat(10) { p.read(chunk); if (p.level > 0.01) heard++ }
            assertEquals(0, heard, "played before the laptop said the sound was over")
            p.status(counter, idle = true)
            repeat(100) { p.read(chunk); if (p.level > 0.01) heard++ }
            assertTrue(heard >= 4, "heard $heard")
        }
        assertEquals(0, p.interruptions)
        assertEquals(0, p.lost)
    }

    @Test fun runningDryBeforeTheLaptopSaysItStoppedIsNotAnInterruption() {
        val p = Playout()
        val chunk = ShortArray(Protocol.SAMPLES_PER_PACKET)
        for (c in 0L until 20) p.put(c, tone(c))
        repeat(60) { p.read(chunk) }
        p.status(20, idle = true)
        for (c in 20L until 40) p.put(c, tone(c))
        assertEquals(0, p.interruptions)
    }

    @Test fun asksForMissingPacketsIncludingTheLastOnes() {
        val p = Playout()
        for (c in listOf(0L, 1, 4, 5)) p.put(c, tone(c))
        assertEquals(listOf(2L, 3L), p.missing(0))
        assertEquals(emptyList(), p.missing(10))
        assertEquals(listOf(2L, 3L), p.missing(25))
        p.put(2, tone(2)); p.put(3, tone(3))
        assertEquals(emptyList(), p.missing(100))
        p.status(8, idle = true)
        assertEquals(listOf(6L, 7L), p.missing(100))
    }

    @Test fun speedChangeKeepsHighNotesClean() {
        val freq = 12000.0
        var counter = 0L
        val r = Resampler { tone(counter++, freq) }
        val ratio = 1.0007
        val out = ShortArray(48000 * 2)
        r.read(out, ratio)
        // Remove the best-fitting sine at the expected pitch. What is left is distortion.
        val w = 2 * PI * freq * ratio / 48000
        var s = 0.0; var c = 0.0; val from = 1000; val n = 40000
        for (i in from until from + n) { s += out[i * 2] * sin(w * i); c += out[i * 2] * cos(w * i) }
        s *= 2.0 / n; c *= 2.0 / n
        var left = 0.0; var all = 0.0
        for (i in from until from + n) { val x = out[i * 2].toDouble(); left += (x - s * sin(w * i) - c * cos(w * i)).pow(2); all += x * x }
        val db = 10 * log10(all / left)
        assertTrue(db > 70, "signal to noise $db dB")
        assertEquals(8000.0, hypot(s, c), 80.0)
    }
}
