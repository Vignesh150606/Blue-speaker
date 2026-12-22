package io.github.vignesh150606.bluespeaker.engine

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.sin
import kotlin.math.sqrt

/**
 * Bass, treble and extra loudness, with a limiter that keeps the result from distorting.
 *
 * With everything at 0 the sound comes out exactly as it went in, [DELAY] frames later.
 */
class Tone {
    /** All in decibels. Safe to change from any thread while playing. */
    @Volatile var bass = 0f
    @Volatile var treble = 0f
    @Volatile var boost = 0f

    private var bassNow = 0.0
    private var trebleNow = 0.0
    private var boostNow = 0.0
    private var gain = 1.0
    private val low = Shelf(BASS_HZ, high = false)
    private val high = Shelf(TREBLE_HZ, high = true)

    // The limiter looks ahead, so it can turn down smoothly before a peak instead of at it.
    private val waiting = DoubleArray(DELAY * 2)
    private val needed = DoubleArray(DELAY) { 1.0 }
    private val held = DoubleArray(DELAY) { 1.0 }
    private var heldSum = DELAY.toDouble()
    private var release = 1.0
    private var at = 0

    /** Changes [samples], which are 16-bit stereo, in place. */
    fun process(samples: ShortArray) {
        glide()
        for (i in samples.indices step 2) {
            val left = high.left(low.left(samples[i].toDouble())) * gain
            val right = high.right(low.right(samples[i + 1].toDouble())) * gain
            val turnDown = limit(max(abs(left), abs(right)))
            samples[i] = Math.round(waiting[at * 2] * turnDown).coerceIn(-32768, 32767).toShort()
            samples[i + 1] = Math.round(waiting[at * 2 + 1] * turnDown).coerceIn(-32768, 32767).toShort()
            waiting[at * 2] = left
            waiting[at * 2 + 1] = right
            at = (at + 1) % DELAY
        }
    }

    /** Moves towards the wanted settings a little at a time, so that a change does not click. */
    private fun glide() {
        fun step(now: Double, wanted: Float) = now + (wanted - now).coerceIn(-MAX_STEP_DB, MAX_STEP_DB)
        if (bassNow != bass.toDouble()) {
            bassNow = step(bassNow, bass)
            low.set(bassNow)
        }
        if (trebleNow != treble.toDouble()) {
            trebleNow = step(trebleNow, treble)
            high.set(trebleNow)
        }
        if (boostNow != boost.toDouble()) {
            boostNow = step(boostNow, boost)
            gain = 10.0.pow(boostNow / 20)
        }
    }

    /**
     * How much to turn down the sample that arrived [DELAY] frames ago, given the newest [peak].
     *
     * Each gain is the lowest that any sample in the window needs, averaged over a window of the
     * same length. So by the time a peak comes out, the average holds only gains low enough for it.
     */
    private fun limit(peak: Double): Double {
        // Output the average for the sample leaving now, before the newest one joins.
        val result = min(1.0, heldSum / DELAY)
        needed[at] = if (peak > CEILING) CEILING / peak else 1.0
        var lowest = 1.0
        for (value in needed) if (value < lowest) lowest = value
        release = min(lowest, release + (1 - release) * RELEASE)
        if (release > 0.9999) release = min(lowest, 1.0)
        heldSum += release - held[at]
        held[at] = release
        if (at == 0) heldSum = held.sum() // stops rounding errors from adding up
        return result
    }

    /** Raises or lowers everything below (or above) a frequency. From the Audio EQ Cookbook. */
    private class Shelf(private val hz: Double, private val high: Boolean) {
        private var b0 = 1.0
        private var b1 = 0.0
        private var b2 = 0.0
        private var a1 = 0.0
        private var a2 = 0.0
        private val state = DoubleArray(4)

        fun set(db: Double) {
            if (db == 0.0) {
                b0 = 1.0; b1 = 0.0; b2 = 0.0; a1 = 0.0; a2 = 0.0
                return
            }
            val a = 10.0.pow(db / 40)
            val w = 2 * PI * hz / Protocol.SAMPLE_RATE
            val c = if (high) -cos(w) else cos(w)
            val s = 2 * sqrt(a) * sin(w) / 2 * sqrt(2.0)
            val a0 = (a + 1) + (a - 1) * c + s
            val sign = if (high) -1 else 1
            b0 = a * ((a + 1) - (a - 1) * c + s) / a0
            b1 = sign * 2 * a * ((a - 1) - (a + 1) * c) / a0
            b2 = a * ((a + 1) - (a - 1) * c - s) / a0
            a1 = sign * -2 * ((a - 1) + (a + 1) * c) / a0
            a2 = ((a + 1) + (a - 1) * c - s) / a0
        }

        fun left(x: Double) = run(x, 0)
        fun right(x: Double) = run(x, 2)

        private fun run(x: Double, at: Int): Double {
            val y = b0 * x + state[at]
            state[at] = b1 * x - a1 * y + state[at + 1]
            state[at + 1] = b2 * x - a2 * y
            return y
        }
    }

    companion object {
        /** 1.3 ms. */
        const val DELAY = 64
        /** The most that [bass] and [treble] can add or take away. */
        const val MAX_TONE_DB = 8
        /** Sounds about twice as loud. More would mostly be the limiter at work. */
        const val MAX_BOOST_DB = 10

        // Phone speakers make almost no sound below 150 Hz, so lift what they can play.
        private const val BASS_HZ = 250.0
        private const val TREBLE_HZ = 4000.0
        private const val CEILING = 32767.0
        private const val MAX_STEP_DB = 0.25
        private val RELEASE = 1 - exp(-1.0 / (0.12 * Protocol.SAMPLE_RATE))
    }
}
