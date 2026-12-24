package io.github.vignesh150606.bluespeaker.engine

import kotlin.math.abs

/** Where the song was at the moment [atMs], and how fast it goes on. A [speed] of 0 means it is paused. */
data class Timeline(val positionMs: Long, val durationMs: Long, val speed: Float, val atMs: Long) {
    fun at(nowMs: Long) = (positionMs + ((nowMs - atMs) * speed).toLong()).coerceIn(0, durationMs)
}

/**
 * Follows the position the laptop sends twice a second, and only tells when counting on by itself
 * would be wrong. Keeps a jump until the laptop has done it.
 */
class SongPosition(private val tell: (Timeline?) -> Unit) {
    private var told: Timeline? = null

    /** Counts the jumps, so that the laptop does each one once. 0 means none yet. */
    var number = 0
        private set

    /** Where to go, until the laptop has done it. */
    var jump: Long? = null
        private set

    fun jumpTo(positionMs: Long, nowMs: Long) {
        val line = told ?: return
        val to = positionMs.coerceIn(0, line.durationMs)
        number = number % 255 + 1
        jump = to
        told = line.copy(positionMs = to, atMs = nowMs)
        tell(told)
    }

    /** What STATUS says. A length of 0 means the player does not say. */
    fun heard(done: Int, positionMs: Long, durationMs: Long, speedPercent: Int, nowMs: Long) {
        if (jump != null) {
            if (done != number) return // from before the jump
            jump = null
        }
        val now = if (durationMs == 0L) null else Timeline(positionMs, durationMs, speedPercent / 100f, nowMs)
        val before = told
        if (now == null && before == null) return
        if (now != null && before != null && now.durationMs == before.durationMs && now.speed == before.speed &&
            abs(before.at(nowMs) - now.at(nowMs)) < 400
        ) return
        told = now
        tell(now)
    }
}
