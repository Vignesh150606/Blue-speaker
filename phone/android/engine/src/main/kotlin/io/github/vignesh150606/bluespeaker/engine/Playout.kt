package io.github.vignesh150606.bluespeaker.engine

import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sqrt

/** How much delay to accept in exchange for fewer interruptions. */
enum class Mode(val bufferMs: Int) {
    /** Keeps lips and voices together. */
    VIDEO(60),
    /** Rides out bad Wi-Fi. */
    MUSIC(200),
}

/**
 * Turns packets that arrive unevenly, or not at all, into steady sound.
 *
 * The network thread calls [put], [status] and [missing]. The audio thread calls [read].
 */
class Playout(mode: Mode = Mode.VIDEO) {
    var mode: Mode = mode
        @Synchronized set(value) {
            // A longer buffer has to fill first. A shorter one is reached by skipping ahead.
            if (value.bufferMs > field.bufferMs && playing) {
                playing = false
                jumped = true
            }
            field = value
        }

    private val packets = arrayOfNulls<ShortArray>(RING)
    private val askedAt = LongArray(RING)
    private val askedTimes = IntArray(RING)
    private var next = 0L // the packet to play next
    private var end = 0L // one past the newest packet received
    private var announcedEnd = 0L // one past the newest packet the laptop says it sent
    private var playing = false
    private var soundStopped = true
    private var ranDry = false
    private var extraMs = 0
    private var extraChangedAt = 0L
    private var played = 0L // packets handed to the resampler: a clock that needs no clock
    private var smoothedLevel = 0.0
    private var lowestLevel = Int.MAX_VALUE
    private var lowestCount = 0

    // Used to hide jumps between pieces of sound that do not follow each other.
    private var lastLeft = 0
    private var lastRight = 0
    private var jumped = false
    private var previous = SILENCE
    private var missedInRow = 0

    // Used only while two phones play together.
    private var hearing: Long? = null // when the next packet taken from the buffer will be heard
    private var late = 0.0
    private var farOff = 0

    private val resampler = Resampler(::nextPacket)

    val tone = Tone()

    /**
     * When packet 0 is due to be heard, in microseconds by the phone's clock, or null when this
     * phone plays alone. Set while two phones play as left and right.
     */
    @Volatile var due: Long? = null
    /** Moves this phone's sound earlier (or later, if negative), for speakers with a delay Android does not know. */
    @Volatile var earlierMs = 0
    /** How long the phone itself takes, from [read] to the ear. */
    @Volatile private var outputMs = 100
    /** The delay this phone needs between the laptop capturing a sound and the phone playing it. */
    val neededMs: Int get() = targetMs + outputMs + max(0, earlierMs)

    /** Packets that never arrived and were covered up. */
    @Volatile var lost = 0L; private set
    /** Times the sound stopped because nothing had arrived in time. */
    @Volatile var interruptions = 0L; private set
    @Volatile var bufferedMs = 0; private set
    /** Loudness of what is playing, from 0 to 1. */
    @Volatile var level = 0f; private set

    /** True when there is nothing to play, so the audio hardware can rest. */
    val isEmpty: Boolean @Synchronized get() = !playing && end == next

    val targetMs: Int get() = mode.bufferMs + extraMs

    /** Forgets everything waiting. Called for each new connection, whose counters start at 0. */
    @Synchronized
    fun reset() {
        for (slot in packets.indices) clear(slot.toLong())
        next = 0
        end = 0
        announcedEnd = 0
        playing = false
        soundStopped = true
        ranDry = false
        jumped = true
        due = null
    }

    /** @param pcm one packet of stereo samples, or an empty array for silence. */
    @Synchronized
    fun put(counter: Long, pcm: ShortArray) {
        if (counter < next) return // too late, already covered up
        if (ranDry) {
            // More of the same sound arrived after we ran out, so the network was too slow.
            // Wait for a bit more from now on.
            ranDry = false
            interruptions++
            extraMs = min(extraMs + 20, MAX_EXTRA_MS)
            extraChangedAt = played
        }
        if (counter >= next + RING) skipTo(counter - targetMs / Protocol.MS_PER_PACKET)
        val slot = (counter % RING).toInt()
        if (packets[slot] != null) return
        packets[slot] = if (pcm.isEmpty()) SILENCE else pcm
        end = max(end, counter + 1)
        // A resent packet from before the sound stopped does not mean it started again.
        if (counter >= announcedEnd) soundStopped = false
    }

    @Synchronized
    fun status(nextCounter: Long, idle: Boolean) {
        announcedEnd = max(announcedEnd, nextCounter)
        if (idle && nextCounter >= end) {
            soundStopped = true
            ranDry = false
        }
    }

    /** Packets to ask for again. Each is requested a few times, with a pause for the answer. */
    @Synchronized
    fun missing(nowMs: Long): List<Long> {
        val result = ArrayList<Long>()
        // Never ask for more than we would wait for anyway.
        val last = min(max(end, announcedEnd), next + RING)
        for (counter in next until last) {
            val slot = (counter % RING).toInt()
            if (packets[slot] != null || askedTimes[slot] >= 5) continue
            if (askedTimes[slot] > 0 && nowMs - askedAt[slot] < 20) continue
            askedAt[slot] = nowMs
            askedTimes[slot]++
            result += counter
            if (result.size == 64) break
        }
        return result
    }

    /**
     * Fills [out] with sound, or silence if there is none. Never blocks for long.
     *
     * @param heardAt when the start of [out] will be heard, in microseconds by the phone's clock,
     *   or null if Android cannot tell yet. Needed to play in step with another phone.
     */
    @Synchronized
    fun read(out: ShortArray, now: Long = 0, heardAt: Long? = null) {
        if (heardAt != null) outputMs = ((heardAt - now) / 1000).toInt().coerceIn(0, 1000)
        val schedule = due
        if (schedule != null && heardAt != null) {
            hearing = heardAt + earlierMs * 1000 + toUs(resampler.held)
            resampler.read(out, ratioOnTime(schedule))
        } else {
            hearing = null
            resampler.read(out, ratio())
        }
        tone.process(out)
        var sum = 0.0
        for (s in out) sum += s.toDouble() * s
        level = (sqrt(sum / out.size) / 32768).toFloat()
    }

    /**
     * Speed that nudges the buffer towards its target. The two devices' clocks differ by a few
     * parts in 100,000, which would empty or fill the buffer within minutes if left alone.
     */
    private fun ratio(): Double {
        val buffered = (end - next) * Protocol.FRAMES_PER_PACKET + resampler.held
        bufferedMs = (buffered / FRAMES_PER_MS).toInt()
        if (!playing || soundStopped) return 1.0
        smoothedLevel += (buffered - smoothedLevel) * 0.005
        val error = smoothedLevel - targetMs * FRAMES_PER_MS
        return 1 + (error * 2e-6).coerceIn(-MAX_SPEED_CHANGE, MAX_SPEED_CHANGE)
    }

    /** Speed that keeps the sound on schedule while two phones play together. */
    private fun ratioOnTime(schedule: Long): Double {
        val buffered = (end - next) * Protocol.FRAMES_PER_PACKET + resampler.held
        bufferedMs = (buffered / FRAMES_PER_MS).toInt()
        if (!playing) return 1.0
        val lateNow = (hearing!! - schedule - next * US_PER_PACKET).toDouble()
        late += (lateNow - late) * 0.05
        // Far off, for example after a stall. Bending the speed would take too long, so start again.
        farOff = if (abs(lateNow) > FAR_OFF_US) farOff + 1 else 0
        if (farOff > 10) {
            playing = false
            jumped = true
        }
        return 1 + (late * 1e-6).coerceIn(-MAX_SPEED_CHANGE, MAX_SPEED_CHANGE)
    }

    /** Starts exactly when the sound is due, even in the middle of a packet. */
    private fun startOnTime(schedule: Long): ShortArray? {
        val frame = (hearing!! - schedule) * FRAMES_PER_MS / 1000
        val wanted = Math.floorDiv(frame, Protocol.FRAMES_PER_PACKET.toLong())
        if (wanted < next || wanted >= end) return null
        skipTo(wanted)
        val packet = packets[(next % RING).toInt()] ?: return null
        playing = true
        jumped = true
        late = 0.0
        farOff = 0
        clear(next++)
        previous = packet
        missedInRow = 0
        val skip = Math.floorMod(frame, Protocol.FRAMES_PER_PACKET.toLong()).toInt().coerceAtMost(Protocol.FRAMES_PER_PACKET - SMOOTH_FRAMES)
        return smooth(packet.copyOfRange(skip * 2, packet.size))
    }

    private fun nextPacket(): ShortArray {
        val packet = choosePacket()
        hearing = hearing?.plus(toUs(packet.size / 2.0))
        return packet
    }

    private fun toUs(frames: Double) = (frames * 1000 / FRAMES_PER_MS).toLong()

    private fun choosePacket(): ShortArray {
        played++
        val schedule = due.takeIf { hearing != null }
        val waiting = (end - next).toInt()
        val target = targetMs / Protocol.MS_PER_PACKET

        if (!playing && schedule != null) return startOnTime(schedule) ?: smooth(SILENCE)
        if (!playing) {
            // A sound shorter than the buffer would otherwise never start.
            val ready = waiting >= target || (soundStopped && waiting > 0)
            if (!ready) return smooth(SILENCE)
            if (waiting > target) skipTo(end - target)
            playing = true
            jumped = true
            smoothedLevel = target.toDouble() * Protocol.FRAMES_PER_PACKET
            resetLowest()
        }

        if (next >= end) {
            playing = false
            ranDry = !soundStopped
            jumped = true
            return smooth(SILENCE)
        }

        if (schedule == null) catchUp(waiting, target)
        val slot = (next % RING).toInt()
        val packet = packets[slot]
        clear(next)
        next++
        if (packet == null) {
            lost++
            return coverUp()
        }
        if (missedInRow > 0) jumped = true
        missedInRow = 0
        previous = packet
        return smooth(packet)
    }

    /** Skips ahead if far more than needed has been waiting for a while, such as after a stall. */
    private fun catchUp(waiting: Int, target: Int) {
        lowestLevel = min(lowestLevel, waiting)
        if (++lowestCount < 400) return // 2 seconds
        val tooMany = lowestLevel - target
        if (tooMany * Protocol.MS_PER_PACKET > 60) {
            skipTo(next + tooMany)
            smoothedLevel = target.toDouble() * Protocol.FRAMES_PER_PACKET
        }
        // After a calm minute, try a slightly shorter delay again.
        if (extraMs > 0 && played - extraChangedAt > 12_000) {
            extraMs -= 10
            extraChangedAt = played
        }
        resetLowest()
    }

    private fun resetLowest() {
        lowestLevel = Int.MAX_VALUE
        lowestCount = 0
    }

    private fun skipTo(counter: Long) {
        if (counter <= next) return
        for (c in next until min(counter, next + RING)) clear(c)
        next = counter
        end = max(end, next)
        jumped = true
    }

    private fun clear(counter: Long) {
        val slot = (counter % RING).toInt()
        packets[slot] = null
        askedTimes[slot] = 0
    }

    /** Replaces a lost packet with the previous one played backwards, fading out if more are lost. */
    private fun coverUp(): ShortArray {
        val from = 1f - missedInRow / 3f
        val to = 1f - (missedInRow + 1) / 3f
        missedInRow++
        if (from <= 0f) return smooth(SILENCE)
        val out = ShortArray(Protocol.SAMPLES_PER_PACKET)
        val frames = Protocol.FRAMES_PER_PACKET
        for (i in 0 until frames) {
            val gain = from + (to - from) * i / frames
            val mirrored = if (missedInRow % 2 == 1) frames - 1 - i else i
            out[i * 2] = (previous[mirrored * 2] * gain).toInt().toShort()
            out[i * 2 + 1] = (previous[mirrored * 2 + 1] * gain).toInt().toShort()
        }
        return smooth(out)
    }

    /** Removes the click at a jump by sliding from the last sample to the new sound over 1 ms. */
    private fun smooth(packet: ShortArray): ShortArray {
        var result = packet
        if (jumped) {
            jumped = false
            val gapLeft = lastLeft - packet[0]
            val gapRight = lastRight - packet[1]
            if (gapLeft != 0 || gapRight != 0) {
                result = packet.copyOf()
                for (i in 0 until SMOOTH_FRAMES) {
                    val part = 1f - i.toFloat() / SMOOTH_FRAMES
                    result[i * 2] = (packet[i * 2] + gapLeft * part).toInt().coerceIn(-32768, 32767).toShort()
                    result[i * 2 + 1] = (packet[i * 2 + 1] + gapRight * part).toInt().coerceIn(-32768, 32767).toShort()
                }
            }
        }
        lastLeft = result[result.size - 2].toInt()
        lastRight = result[result.size - 1].toInt()
        return result
    }

    private companion object {
        const val RING = 512 // about 2.5 seconds
        const val MAX_EXTRA_MS = 200
        const val SMOOTH_FRAMES = 48
        const val US_PER_PACKET = Protocol.MS_PER_PACKET * 1000L
        const val FAR_OFF_US = 15_000
        const val FRAMES_PER_MS = Protocol.SAMPLE_RATE / 1000
        const val MAX_SPEED_CHANGE = 0.004 // 0.4%, too little to hear
        val SILENCE = ShortArray(Protocol.SAMPLES_PER_PACKET)
    }
}
