package io.github.vignesh150606.bluespeaker.engine

import kotlin.math.PI
import kotlin.math.floor
import kotlin.math.sin
import kotlin.math.sqrt

/**
 * Plays audio very slightly faster or slower, to keep the phone's clock in step with the laptop's.
 *
 * Each output sample is a weighted sum of the 32 input samples around it (a windowed sinc).
 * Simpler interpolation dulls high notes, by an amount that would drift up and down audibly.
 */
class Resampler(private val source: () -> ShortArray) {
    private val buffer = FloatArray(BUFFER_FRAMES * 2)
    private var filled = TAPS / 2 - 1 // starts with silence before the first sample
    private var position = (TAPS / 2 - 1).toDouble()

    /** Frames taken from the source but not yet played. */
    val held: Double get() = filled - position

    /** Fills [out] with stereo samples, reading [ratio] input samples for each output sample. */
    fun read(out: ShortArray, ratio: Double) {
        for (i in out.indices step 2) {
            var base = floor(position).toInt()
            while (base + TAPS / 2 >= filled) {
                feed()
                base = floor(position).toInt()
            }
            val phase = (position - base) * PHASES
            val row = phase.toInt()
            val blend = (phase - row).toFloat()
            var left = 0f
            var right = 0f
            var at = (base - TAPS / 2 + 1) * 2
            val table = row * TAPS
            for (tap in 0 until TAPS) {
                val a = WEIGHTS[table + tap]
                val weight = a + (WEIGHTS[table + tap + TAPS] - a) * blend
                left += buffer[at++] * weight
                right += buffer[at++] * weight
            }
            out[i] = toSample(left)
            out[i + 1] = toSample(right)
            position += ratio
        }
    }

    private fun feed() {
        val packet = source()
        if (filled + packet.size / 2 > BUFFER_FRAMES) {
            val drop = floor(position).toInt() - TAPS / 2 + 1
            buffer.copyInto(buffer, 0, drop * 2, filled * 2)
            filled -= drop
            position -= drop
        }
        for (i in packet.indices) buffer[filled * 2 + i] = packet[i].toFloat()
        filled += packet.size / 2
    }

    private fun toSample(value: Float) = Math.round(value).coerceIn(-32768, 32767).toShort()

    private companion object {
        const val TAPS = 32
        const val PHASES = 256
        const val BUFFER_FRAMES = 1024
        const val BETA = 8.0

        val WEIGHTS = FloatArray((PHASES + 1) * TAPS).also { table ->
            for (row in 0..PHASES) {
                val weights = DoubleArray(TAPS) { tap ->
                    val x = tap - (TAPS / 2 - 1) - row.toDouble() / PHASES
                    val edge = x / (TAPS / 2)
                    val window = if (edge * edge < 1) bessel(BETA * sqrt(1 - edge * edge)) / bessel(BETA) else 0.0
                    (if (x == 0.0) 1.0 else sin(PI * x) / (PI * x)) * window
                }
                val sum = weights.sum()
                for (tap in 0 until TAPS) table[row * TAPS + tap] = (weights[tap] / sum).toFloat()
            }
        }

        fun bessel(x: Double): Double {
            var sum = 1.0
            var term = 1.0
            for (k in 1..30) {
                term *= (x / 2 / k) * (x / 2 / k)
                sum += term
            }
            return sum
        }
    }
}
