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
import kotlin.math.abs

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
        /** When frame 0 of the track was heard, or would have been, in microseconds. */
        var begin: Long? = null
        var startedAt = System.nanoTime()
        try {
            track.play()
            while (running) {
                val now = System.nanoTime() / 1000
                val heardAt = begin?.plus(framesToUs(written))
                if (heardAt != null) latencyMs = ((heardAt - now) / 1000).toInt().coerceIn(0, 1000)
                playout.read(chunk, now, heardAt)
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
                    begin = null
                    startedAt = System.nanoTime()
                    track.play()
                    quiet = 0
                }

                if (written % (Protocol.SAMPLE_RATE / 10) == 0L) {
                    // Unknown for a moment after starting. Then keep the last answer.
                    track.routedDevice?.type?.let { onSpeaker = it == AudioDeviceInfo.TYPE_BUILTIN_SPEAKER || it == TYPE_BUILTIN_SPEAKER_SAFE }
                    if (!onSpeaker) playout.tone.boost = 0f
                }
                // Often until Android first knows, then now and then.
                val knownFor = if (begin == null) Protocol.SAMPLE_RATE / 50 else Protocol.SAMPLE_RATE / 2
                if (written % knownFor == 0L && track.getTimestamp(timestamp) && timestamp.nanoTime > startedAt) {
                    val measured = timestamp.nanoTime / 1000 - framesToUs(timestamp.framePosition)
                    val before = begin
                    // Average out the small errors, but follow at once if the track really stopped for a moment.
                    begin = if (before == null || abs(measured - before) > 5000) measured else before + (measured - before) / 4
                }
                if (written % (Protocol.SAMPLE_RATE / 2) == 0L) {
                    // Start with the shortest delay, and give the phone more slack only if it stutters.
                    if (track.underrunCount > underruns) {
                        underruns = track.underrunCount
                        track.setBufferSizeInFrames(track.bufferSizeInFrames + burst)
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

    private fun framesToUs(frames: Long) = frames * 1_000_000 / Protocol.SAMPLE_RATE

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
