package io.github.vignesh150606.bluespeaker

import android.Manifest
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.EventChannel
import io.flutter.plugin.common.MethodChannel
import io.github.vignesh150606.bluespeaker.engine.Laptop
import io.github.vignesh150606.bluespeaker.engine.Mode
import io.github.vignesh150606.bluespeaker.engine.PairingCode
import kotlin.math.roundToInt

/** Connects the Flutter screens to the speaker. */
class MainActivity : FlutterActivity() {
    private val main = Handler(Looper.getMainLooper())
    private val settings by lazy { Speaker.settings(this) }

    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        val messenger = flutterEngine.dartExecutor.binaryMessenger
        Speaker.load(this)

        MethodChannel(messenger, "bluespeaker").setMethodCallHandler { call, result ->
            when (call.method) {
                "laptops" -> result.success(LaptopStore.get(this).all().map { mapOf("id" to LaptopStore.encode(it.id), "name" to it.name) })
                "pair" -> result.success(pair(call.arguments as String))
                "connect" -> {
                    val laptop = LaptopStore.get(this).find(call.arguments as String)
                    if (laptop != null) start(laptop)
                    result.success(laptop != null)
                }
                "disconnect" -> { SpeakerService.disconnect(this); result.success(null) }
                "press" -> { SpeakerService.press(this, call.arguments as String); result.success(null) }
                "jump" -> { SpeakerService.jump(this, (call.arguments as Number).toLong()); result.success(null) }
                "networkSettings" -> {
                    // The page with both Wi-Fi and the hotspot. Not every phone has it.
                    try {
                        startActivity(android.content.Intent(android.provider.Settings.ACTION_WIRELESS_SETTINGS))
                    } catch (_: android.content.ActivityNotFoundException) {
                        startActivity(android.content.Intent(android.provider.Settings.ACTION_SETTINGS))
                    }
                    result.success(null)
                }
                "resume" -> { SpeakerService.resume(this); result.success(null) }
                "forget" -> { LaptopStore.get(this).remove(call.arguments as String); result.success(null) }
                "mode" -> result.success(Speaker.playout.mode.name)
                "connectsItself" -> result.success(Speaker.connectsItself)
                "setConnectsItself" -> {
                    Speaker.connectsItself = call.arguments as Boolean
                    settings.edit().putBoolean("connectsItself", Speaker.connectsItself).apply()
                    result.success(null)
                }
                "setMode" -> {
                    val mode = Mode.valueOf(call.arguments as String)
                    Speaker.playout.mode = mode
                    settings.edit().putString("mode", mode.name).apply()
                    result.success(null)
                }
                "sound" -> result.success(
                    listOf(
                        Speaker.volume.get(), Speaker.playout.tone.bass.roundToInt(), Speaker.playout.tone.treble.roundToInt(),
                        Speaker.output?.onSpeaker == true, Speaker.playout.earlierMs,
                    ),
                )
                "setVolume" -> { Speaker.volume.set(call.arguments as Int); result.success(null) }
                "setTone" -> {
                    val (bass, treble) = (call.arguments as List<*>).map { (it as Int).toFloat() }
                    Speaker.playout.tone.bass = bass
                    Speaker.playout.tone.treble = treble
                    settings.edit().putFloat("bass", bass).putFloat("treble", treble).apply()
                    result.success(null)
                }
                "setEarlier" -> {
                    Speaker.playout.earlierMs = call.arguments as Int
                    settings.edit().putInt("earlierMs", Speaker.playout.earlierMs).apply()
                    result.success(null)
                }
                else -> result.notImplemented()
            }
        }

        EventChannel(messenger, "bluespeaker/state").setStreamHandler(object : EventChannel.StreamHandler {
            override fun onListen(arguments: Any?, events: EventChannel.EventSink) {
                Speaker.onChange = { events.success(describe(it)) }
                events.success(describe(Speaker.state))
            }

            override fun onCancel(arguments: Any?) {
                Speaker.onChange = null
            }
        })

        // Loudness and delay, 30 times a second while the screen wants them.
        EventChannel(messenger, "bluespeaker/meter").setStreamHandler(object : EventChannel.StreamHandler {
            private var tick: Runnable? = null

            override fun onListen(arguments: Any?, events: EventChannel.EventSink) {
                tick = object : Runnable {
                    override fun run() {
                        val output = Speaker.output
                        val delay = Speaker.playout.bufferedMs + (output?.latencyMs ?: 0) + LAPTOP_DELAY_MS
                        events.success(listOf((output?.level ?: 0f).toDouble(), delay, Speaker.playout.interruptions, Speaker.playing))
                        main.postDelayed(this, 33)
                    }
                }.also(main::post)
            }

            override fun onCancel(arguments: Any?) {
                tick?.let(main::removeCallbacks)
            }
        })
    }

    /** Opening the app connects to the last laptop, unless the person has only just stopped it. */
    override fun onStart() {
        super.onStart()
        val justStopped = Speaker.endedAt?.let { SystemClock.elapsedRealtime() - it < JUST_NOW_MS } == true
        if (!Speaker.connectsItself || justStopped || Speaker.state.phase != Speaker.Phase.OFF) return
        LaptopStore.get(this).all().firstOrNull()?.let(::start)
    }

    private fun describe(state: Speaker.State) = mapOf(
        "phase" to state.phase.name, "laptop" to state.laptop, "held" to state.held, "problem" to state.problem,
        "buttonsWork" to state.buttonsWork, "part" to state.part.name, "together" to state.together, "clue" to state.clue?.name,
        "hasNext" to (state.player?.hasNext ?: true), "hasPrevious" to (state.player?.hasPrevious ?: true),
        "timeline" to state.timeline?.let {
            mapOf("position" to it.at(System.nanoTime() / 1_000_000), "duration" to it.durationMs, "speed" to it.speed.toDouble(), "canSeek" to (state.player?.canSeek == true))
        },
        "song" to state.song?.let {
            // The number tells the screen that it is the same picture as before.
            mapOf("title" to it.title, "artist" to it.artist, "cover" to it.cover, "coverId" to System.identityHashCode(it.cover))
        },
    )

    private fun pair(text: String): String = when (val result = PairingCode.parse(text)) {
        PairingCode.NotOurs -> "NOT_OURS"
        PairingCode.NewerVersion -> "NEWER_VERSION"
        is PairingCode.Valid -> {
            val code = result.code
            start(Laptop(code.laptopId, code.secret, "your laptop", code.addresses, code.port))
            "OK"
        }
    }

    private fun start(laptop: Laptop) {
        // Only affects whether the "playing" notification is visible, so the answer is not needed.
        if (Build.VERSION.SDK_INT >= 33) requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
        SpeakerService.connect(this, laptop)
    }

    private companion object {
        /** Measured: Windows hands over sound about 27 ms after playing it. */
        const val LAPTOP_DELAY_MS = 27
        const val JUST_NOW_MS = 5 * 60_000L
    }
}
