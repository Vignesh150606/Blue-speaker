package io.github.vignesh150606.bluespeaker.engine

import kotlin.math.abs

/**
 * Works out how far the laptop's clock is ahead of this phone's, in microseconds.
 *
 * Each PING and its answer give four times, and half the difference between the two directions
 * is the offset, as in NTP. Wi-Fi holds some packets back in one direction only, which spoils
 * the sum, so of the last few answers only the one that came back fastest counts.
 */
class SharedClock {
    private class Answer(val offset: Double, val roundTrip: Long)

    private val answers = ArrayDeque<Answer>()

    /** Null until the first answer. */
    var offset: Double? = null
        private set

    /**
     * @param sent when the PING left, and [received] when the answer came, by the phone's clock
     * @param answered when the laptop answered, by its own clock, [held] after the PING had arrived
     */
    fun add(sent: Long, received: Long, answered: Long, held: Long) {
        val arrived = answered - held
        answers += Answer(((arrived - sent) + (answered - received)) / 2.0, received - sent - held)
        if (answers.size > KEPT) answers.removeFirst()
        val best = answers.minBy { it.roundTrip }.offset
        val now = offset
        // Gently, because which answer is the fastest keeps changing.
        offset = if (now == null || abs(best - now) > 20_000) best else now + (best - now) * 0.2
    }

    private companion object {
        const val KEPT = 24 // six seconds: long enough for a quick answer, too short for the clocks to drift
    }
}
