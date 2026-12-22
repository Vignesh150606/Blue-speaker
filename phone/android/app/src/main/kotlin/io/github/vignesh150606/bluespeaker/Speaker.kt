package io.github.vignesh150606.bluespeaker

import android.os.Handler
import android.os.Looper
import io.github.vignesh150606.bluespeaker.engine.Mode
import io.github.vignesh150606.bluespeaker.engine.Playout

/** What the speaker is doing. Shared by the service, which changes it, and the screen, which shows it. */
object Speaker {
    enum class Phase { OFF, SEARCHING, RECONNECTING, CONNECTED }

    data class State(
        val phase: Phase = Phase.OFF,
        val laptop: String = "",
        /** Quiet because of a call, another app or unplugged headphones. */
        val held: Boolean = false,
        /** Why it stopped, or null if the person stopped it. */
        val problem: String? = null,
        /** Whether the laptop follows play, next and previous. */
        val buttonsWork: Boolean = false,
    )

    private val main = Handler(Looper.getMainLooper())
    val playout = Playout(Mode.VIDEO)
    var output: AudioOutput? = null

    /** Called on the main thread. */
    var onChange: ((State) -> Unit)? = null

    /** The laptop has made sound in the last moment. The closest thing to knowing whether it plays. */
    val sounding: Boolean get() = output?.sounding == true

    var state = State()
        private set

    fun update(change: (State) -> State) {
        main.post {
            state = change(state)
            onChange?.invoke(state)
        }
    }
}
