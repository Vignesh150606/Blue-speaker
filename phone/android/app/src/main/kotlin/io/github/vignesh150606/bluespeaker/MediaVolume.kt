package io.github.vignesh150606.bluespeaker

import android.media.AudioManager
import io.github.vignesh150606.bluespeaker.engine.PhoneVolume
import io.github.vignesh150606.bluespeaker.engine.Tone
import kotlin.math.roundToInt

/**
 * One scale for Android's own volume (up to 100) and the extra loudness above it (up to 200).
 *
 * The extra part exists only at full volume on the phone's own speaker. Headphones are already
 * loud enough to harm hearing, and other speakers have their own volume.
 */
class MediaVolume(private val audio: AudioManager) : PhoneVolume {
    private val tone = Speaker.playout.tone
    // Android counts in steps, often 15 of them.
    private val steps = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)

    @Synchronized override fun get(): Int {
        val step = audio.getStreamVolume(AudioManager.STREAM_MUSIC)
        if (step < steps || !onSpeaker) tone.boost = 0f // someone used the phone's buttons, or plugged something in
        return (step * 100f / steps + tone.boost * 100 / Tone.MAX_BOOST_DB).roundToInt()
    }

    @Synchronized override fun set(percent: Int) {
        audio.setStreamVolume(AudioManager.STREAM_MUSIC, (percent.coerceIn(0, 100) * steps / 100f).roundToInt(), 0)
        tone.boost = if (onSpeaker) (percent - 100).coerceIn(0, 100) * Tone.MAX_BOOST_DB / 100f else 0f
    }

    private val onSpeaker get() = Speaker.output?.onSpeaker == true
}
