package io.github.vignesh150606.bluespeaker

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioDeviceInfo
import android.media.AudioFormat
import android.media.AudioManager
import android.media.AudioTimestamp
import android.media.AudioTrack
import android.os.Process
import io.github.vignesh150606.bluespeaker.engine.Playout
import io.github.vignesh150606.bluespeaker.engine.Protocol
import kotlin.concurrent.thread

/** Moves sound from [playout] to the phone's speaker on its own high-priority thread. */
class AudioOutput(context: Context, private val playout: Playout) {
    private val burst = context.getSystemService(AudioManager::class.java)
        .getProperty(AudioManager.PROPERTY_OUTPUT_FRAMES_PER_BUFFER)?.toIntOrNull() ?: 240
    @Volatile private var running = true

    /** Silences the phone without falling behind, for calls and other apps. */
    @Volatile var held = false
    /** Loudness of what is playing now, from 0 to 1. */
    @Volatile var level = 0f; private set
    /** False once the laptop has been quiet for a moment, as after pausing a video. */
    @Volatile var sounding = false; private set
    /** Playing on the phone's own speaker, not on headphones or another device. */
    @Volatile var onSpeaker = false; private set
    /** How long the phone itself takes between receiving sound and playing it. */
    @Volatile var latencyMs = 0; private set

    private val worker = thread(name = "Audio output") {
        Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO)
        while (running) play()
    }

    fun stop() {
        running = false
        worker.join(1000)
    }

    /** Plays until stopped, or until Android invalidates the track, for example when headphones are plugged in. */
    private fun play() {
        val track = createTrack()
        val chunk = ShortArray(Protocol.SAMPLES_PER_PACKET)
        val timestamp = AudioTimestamp()
        var written = 0L
        var underruns = 0
        var quiet = 0
        var silentFor = 0
        try {
            track.play()
            while (running) {
                playout.read(chunk)
                if (held) chunk.fill(0)
                level = if (held) 0f else playout.level
                silentFor = if (playout.level == 0f) silentFor + 1 else 0
                sounding = silentFor < SILENT_AFTER

                val result = track.write(chunk, 0, chunk.size)
                if (result < 0) return
                written += Protocol.FRAMES_PER_PACKET

                quiet = if (playout.isEmpty) quiet + 1 else 0
                if (quiet > REST_AFTER) {
                    // Nothing for 10 seconds: let the audio hardware sleep until sound arrives.
                    track.pause()
                    while (running && playout.isEmpty) Thread.sleep(10)
                    track.play()
                    quiet = 0
                }

                if (written % (Protocol.SAMPLE_RATE / 10) == 0L) {
                    // Unknown for a moment after starting. Then keep the last answer.
                    track.routedDevice?.type?.let { onSpeaker = it == AudioDeviceInfo.TYPE_BUILTIN_SPEAKER || it == TYPE_BUILTIN_SPEAKER_SAFE }
                    if (!onSpeaker) playout.tone.boost = 0f
                }
                if (written % (Protocol.SAMPLE_RATE / 2) == 0L) {
                    // Start with the shortest delay, and give the phone more slack only if it stutters.
                    if (track.underrunCount > underruns) {
                        underruns = track.underrunCount
                        track.setBufferSizeInFrames(track.bufferSizeInFrames + burst)
                    }
                    if (track.getTimestamp(timestamp)) {
                        val playedNow = timestamp.framePosition +
                            (System.nanoTime() - timestamp.nanoTime) * Protocol.SAMPLE_RATE / 1_000_000_000
                        latencyMs = ((written - playedNow) * 1000 / Protocol.SAMPLE_RATE).toInt().coerceIn(0, 1000)
                    }
                }
            }
        } finally {
            level = 0f
            track.release()
        }
    }

    private fun createTrack(): AudioTrack {
        val format = AudioFormat.Builder()
            .setSampleRate(Protocol.SAMPLE_RATE)
            .setChannelMask(AudioFormat.CHANNEL_OUT_STEREO)
            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
            .build()
        val smallest = AudioTrack.getMinBufferSize(
            Protocol.SAMPLE_RATE, AudioFormat.CHANNEL_OUT_STEREO, AudioFormat.ENCODING_PCM_16BIT,
        )
        val track = AudioTrack.Builder()
            .setAudioAttributes(ATTRIBUTES)
            .setAudioFormat(format)
            .setBufferSizeInBytes(maxOf(smallest, burst * 8 * 4))
            .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY)
            .build()
        track.setBufferSizeInFrames(maxOf(burst * 2, Protocol.FRAMES_PER_PACKET * 2))
        return track
    }

    companion object {
        private const val TYPE_BUILTIN_SPEAKER_SAFE = 24 // has a name only from Android 11 on
        private const val SILENT_AFTER = 500 / Protocol.MS_PER_PACKET
        private const val REST_AFTER = 10_000 / Protocol.MS_PER_PACKET

        val ATTRIBUTES: AudioAttributes = AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_MEDIA)
            .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
            .build()
    }
}
