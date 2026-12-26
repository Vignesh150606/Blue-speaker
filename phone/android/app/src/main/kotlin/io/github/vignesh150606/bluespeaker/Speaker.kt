package io.github.vignesh150606.bluespeaker

import android.content.Context
import android.content.SharedPreferences
import android.media.AudioManager
import android.os.Handler
import android.os.Looper
import io.github.vignesh150606.bluespeaker.engine.Clue
import io.github.vignesh150606.bluespeaker.engine.Mode
import io.github.vignesh150606.bluespeaker.engine.Part
import io.github.vignesh150606.bluespeaker.engine.Player
import io.github.vignesh150606.bluespeaker.engine.Playout
import io.github.vignesh150606.bluespeaker.engine.Song
import io.github.vignesh150606.bluespeaker.engine.Timeline

/** What the speaker is doing. Shared by the service, which changes it, and the screen, which shows it. */
object Speaker {
    enum class Phase { OFF, SEARCHING, RECONNECTING, CONNECTED, WAITING }

    data class State(
        val phase: Phase = Phase.OFF,
        val laptop: String = "",
        /** Quiet because of a call, another app or unplugged headphones. */
        val held: Boolean = false,
        /** Why it stopped, or null if the person stopped it. */
        val problem: String? = null,
        /** Whether the laptop follows play, next and previous. */
        val buttonsWork: Boolean = false,
        /** Which side this phone plays, while two play together. */
        val part: Part = Part.BOTH,
        /** Whether other phones play at the same time. */
        val together: Boolean = false,
        /** Why the laptop is most likely not found, or null if there is no telling. */
        val clue: Clue? = null,
        /** What the laptop's player does, or null if the laptop does not know. */
        val player: Player? = null,
        /** What the laptop plays, or null if its player does not say. */
        val song: Song? = null,
        /** Where the song is, or null if its player does not say. */
        val timeline: Timeline? = null,
    )

    private val main = Handler(Looper.getMainLooper())
    val playout = Playout(Mode.VIDEO)
    /** Connect to the last laptop without being asked, and wait for it when it is gone. */
    @Volatile var connectsItself = false
    /** When the service last ended, by the clock that counts from the phone's start. */
    var endedAt: Long? = null
    var output: AudioOutput? = null
    lateinit var volume: MediaVolume
        private set

    /** Brings back the saved settings. Both the screen and the service may be first to need them. */
    fun load(context: Context) {
        if (::volume.isInitialized) return
        volume = MediaVolume(context.applicationContext.getSystemService(AudioManager::class.java))
        val saved = settings(context)
        playout.mode = Mode.valueOf(saved.getString("mode", null) ?: Mode.VIDEO.name)
        connectsItself = saved.getBoolean("connectsItself", false)
        playout.earlierMs = saved.getInt("earlierMs", 0)
        playout.tone.bass = saved.getFloat("bass", 0f)
        playout.tone.treble = saved.getFloat("treble", 0f)
    }

    fun settings(context: Context): SharedPreferences =
        context.applicationContext.getSharedPreferences("settings", Context.MODE_PRIVATE)

    /** Called on the main thread. */
    var onChange: ((State) -> Unit)? = null

    /** Whether to show pause instead of play. If the laptop does not know, sound is the closest thing. */
    val playing: Boolean get() = !state.held && (state.player?.playing ?: (output?.sounding == true))

    var state = State()
        private set

    fun update(change: (State) -> State) {
        main.post {
            state = change(state)
            onChange?.invoke(state)
        }
    }
}
