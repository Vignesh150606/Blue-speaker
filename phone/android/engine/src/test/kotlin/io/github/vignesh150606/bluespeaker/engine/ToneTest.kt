package io.github.vignesh150606.bluespeaker.engine

import kotlin.math.*
import kotlin.random.Random
import kotlin.test.*

class ToneTest {
    private fun sine(hz: Double, peak: Double, seconds: Double = 1.0) = ShortArray((seconds * 48000).toInt() / 240 * 480) {
        (peak * sin(2 * PI * hz * (it / 2) / 48000)).roundToInt().toShort()
    }

    private fun Tone.run(input: ShortArray, before: (Int) -> Unit = {}): ShortArray {
        val out = input.copyOf()
        val chunk = ShortArray(Protocol.SAMPLES_PER_PACKET)
        for (start in out.indices step chunk.size) {
            before(start / chunk.size)
            out.copyInto(chunk, 0, start, start + chunk.size)
            process(chunk)
            chunk.copyInto(out, start)
        }
        return out
    }

    /** Level of the second half in dB, once settings have settled. */
    private fun db(samples: ShortArray): Double {
        val part = samples.drop(samples.size / 2)
        return 20 * log10(sqrt(part.sumOf { it.toDouble() * it } / part.size))
    }

    private fun change(hz: Double, set: Tone.() -> Unit): Double {
        val input = sine(hz, 1000.0)
        return db(Tone().apply(set).run(input)) - db(input)
    }

    @Test fun neutralChangesNothing() {
        val random = Random(1)
        val input = ShortArray(48000) { random.nextInt(-32767, 32768).toShort() }
        val out = Tone().run(input)
        for (i in Tone.DELAY * 2 until out.size) assertEquals(input[i - Tone.DELAY * 2], out[i], "at $i")
    }

    @Test fun eachSettingDoesItsJob() {
        assertEquals(8.0, change(60.0) { bass = 8f }, 0.4)
        assertEquals(0.0, change(4000.0) { bass = 8f }, 0.2)
        assertEquals(-8.0, change(60.0) { bass = -8f }, 0.4)
        assertEquals(8.0, change(14000.0) { treble = 8f }, 0.4)
        assertEquals(0.0, change(250.0) { treble = 8f }, 0.2)
        assertEquals(10.0, change(1000.0) { boost = 10f }, 0.1)
    }

    @Test fun loudSoundNeverClips() {
        val random = Random(2)
        // The worst cases: full-scale bass, a sudden start, and noise.
        val inputs = listOf(sine(60.0, 32767.0), ShortArray(96000) { if (it < 48000) 0 else if (it / 200 % 2 == 0) 32767 else -32768 },
            ShortArray(96000) { random.nextInt(-32768, 32768).toShort() })
        for (input in inputs) {
            val tone = Tone().apply { bass = 8f; treble = 8f; boost = 10f }
            val out = tone.run(input)
            // Clipping shows up as several samples in a row stuck at the very top.
            var stuck = 0
            var longest = 0
            for (i in 2 until out.size) {
                stuck = if (abs(out[i].toInt()) >= 32767 && out[i] == out[i - 2]) stuck + 1 else 0
                longest = max(longest, stuck)
            }
            assertTrue(longest <= 4, "stuck at the top for $longest")
        }
        // A pure tone stays pure: compare it with the best-fitting sine.
        val out = Tone().apply { boost = 10f }.run(sine(1000.0, 32000.0)).toList().chunked(2).map { it[0].toDouble() }.takeLast(24000)
        val a = 2.0 / out.size * out.indices.sumOf { out[it] * sin(2 * PI * 1000 * it / 48000) }
        val b = 2.0 / out.size * out.indices.sumOf { out[it] * cos(2 * PI * 1000 * it / 48000) }
        val wrong = sqrt(out.indices.sumOf { (out[it] - a * sin(2 * PI * 1000 * it / 48000) - b * cos(2 * PI * 1000 * it / 48000)).pow(2) } / out.size)
        assertTrue(wrong / hypot(a, b) < 0.01, "distortion ${wrong / hypot(a, b)}")
    }

    @Test fun changingSettingsDoesNotClick() {
        val hz = 440.0
        val tone = Tone()
        val out = tone.run(sine(hz, 4000.0, 2.0)) { step ->
            if (step % 40 == 0) {
                tone.boost = if (tone.boost == 0f) 10f else 0f
                tone.bass = if (tone.bass == 0f) 8f else -8f
            }
        }
        val steepest = (2 until out.size).maxOf { abs(out[it] - out[it - 2]) }
        val loudest = out.maxOf { abs(it.toInt()) }
        assertTrue(steepest < 2 * PI * hz / 48000 * loudest * 1.25, "steepest $steepest with peaks of $loudest")
    }
}
