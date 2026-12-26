package io.github.vignesh150606.bluespeaker

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ServiceInfo
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.drawable.Icon
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.MediaMetadata
import android.media.session.MediaSession
import android.media.session.PlaybackState
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.PowerManager
import android.os.SystemClock
import android.provider.Settings
import io.github.vignesh150606.bluespeaker.Speaker.Phase
import io.github.vignesh150606.bluespeaker.engine.Clue
import io.github.vignesh150606.bluespeaker.engine.Laptop
import io.github.vignesh150606.bluespeaker.engine.MediaButton
import io.github.vignesh150606.bluespeaker.engine.Part
import io.github.vignesh150606.bluespeaker.engine.Player
import io.github.vignesh150606.bluespeaker.engine.Song
import io.github.vignesh150606.bluespeaker.engine.SpeakerClient
import io.github.vignesh150606.bluespeaker.engine.SpeakerListener
import io.github.vignesh150606.bluespeaker.engine.StopReason
import io.github.vignesh150606.bluespeaker.engine.Timeline
import java.net.InetSocketAddress
import kotlin.concurrent.thread

/** Keeps playing while the screen is off or another app is open. */
class SpeakerService : Service() {
    private lateinit var audio: AudioManager
    private lateinit var focus: AudioFocusRequest
    private lateinit var wakeLock: PowerManager.WakeLock
    private val wifiLocks = mutableListOf<WifiManager.WifiLock>()
    private lateinit var multicastLock: WifiManager.MulticastLock
    private var client: SpeakerClient? = null
    private lateinit var session: MediaSession
    private var cover: Bitmap? = null
    private val main = Handler(Looper.getMainLooper())
    private var shown = ""

    private val headphonesUnplugged = object : BroadcastReceiver() {
        // Don't suddenly play out loud what was private a moment ago.
        override fun onReceive(context: Context, intent: Intent) = hold(true)
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        Speaker.load(this)
        audio = getSystemService(AudioManager::class.java)
        focus = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
            .setAudioAttributes(AudioOutput.ATTRIBUTES)
            .setOnAudioFocusChangeListener { change ->
                when (change) {
                    AudioManager.AUDIOFOCUS_GAIN -> hold(false)
                    AudioManager.AUDIOFOCUS_LOSS, AudioManager.AUDIOFOCUS_LOSS_TRANSIENT -> hold(true)
                }
            }
            .build()

        wakeLock = getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "BlueSpeaker:playing")
        val wifi = applicationContext.getSystemService(WifiManager::class.java)
        // Low latency only works with the screen on, high performance covers the screen being off.
        @Suppress("DEPRECATION")
        wifiLocks += wifi.createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "BlueSpeaker")
        if (Build.VERSION.SDK_INT >= 29) wifiLocks += wifi.createWifiLock(WifiManager.WIFI_MODE_FULL_LOW_LATENCY, "BlueSpeaker")
        multicastLock = wifi.createMulticastLock("BlueSpeaker")

        getSystemService(NotificationManager::class.java)
            .createNotificationChannel(NotificationChannel(CHANNEL, "Playing", NotificationManager.IMPORTANCE_LOW))
        session = MediaSession(this, "Blue Speaker").apply {
            setCallback(object : MediaSession.Callback() {
                override fun onPlay() = press(MediaButton.PLAY_PAUSE)
                override fun onPause() = press(MediaButton.PLAY_PAUSE)
                override fun onSkipToNext() = press(MediaButton.NEXT)
                override fun onSkipToPrevious() = press(MediaButton.PREVIOUS)
                override fun onSeekTo(pos: Long) { client?.jump(pos) }
                override fun onStop() = stopSelf()
                override fun onCustomAction(action: String, extras: Bundle?) = stopSelf()
            })
            isActive = true
        }
        main.post(watchSound)
        registerReceiver(headphonesUnplugged, IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY))
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_CONNECT -> connect()
            in MediaButton.entries.map { it.name } -> if (client != null) press(MediaButton.valueOf(intent!!.action!!)) else stopSelf()
            ACTION_JUMP -> client?.jump(intent!!.getLongExtra("to", 0)) ?: stopSelf()
            ACTION_RESUME -> if (client != null) resume() else stopSelf()
            else -> stopSelf()
        }
        return START_NOT_STICKY
    }

    private fun connect() {
        val laptop = next ?: return stopSelf()
        client?.stop()
        show("Looking for ${laptop.name}")
        wakeUp()

        val store = LaptopStore.get(this)
        val name = Settings.Global.getString(contentResolver, Settings.Global.DEVICE_NAME) ?: Build.MODEL
        lateinit var mine: SpeakerClient
        val listener = object : SpeakerListener {
            // After switching laptops, the old connection may still have something to say.
            private fun ifCurrent(action: () -> Unit) = post { if (client === mine) action() }

            override fun onSearching(again: Boolean) = ifCurrent {
                show(if (again) "Reconnecting to ${laptop.name}" else "Looking for ${laptop.name}")
                Speaker.update { it.copy(phase = if (again) Phase.RECONNECTING else Phase.SEARCHING, laptop = laptop.name, problem = null, clue = null) }
            }

            override fun onConnected(laptopName: String, address: InetSocketAddress) = ifCurrent {
                // Save only now, so a code that never worked leaves nothing behind.
                val found = listOf(address.address.hostAddress!!)
                store.save(Laptop(laptop.id, laptop.secret, laptopName, (found + laptop.addresses).distinct().take(5), address.port))
                if (Speaker.state.phase == Phase.WAITING) wakeUp(byItself = true)
                show("Playing sound from $laptopName")
                Speaker.update { it.copy(phase = Phase.CONNECTED, laptop = laptopName, problem = null, clue = null) }
            }

            override fun onButtonsWork(work: Boolean) = ifCurrent { Speaker.update { it.copy(buttonsWork = work) } }

            override fun onPlayer(player: Player?) = ifCurrent {
                Speaker.update { it.copy(player = player) }
                main.post(watchSound) // now, not at its next turn
            }

            override fun onSong(song: Song?) {
                val picture = song?.cover?.let { BitmapFactory.decodeByteArray(it, 0, it.size) }
                ifCurrent {
                    cover = picture
                    Speaker.update { it.copy(song = song) }
                    main.post(watchSound)
                }
            }

            override fun onTimeline(timeline: Timeline?) = ifCurrent {
                Speaker.update { it.copy(timeline = timeline) }
                main.post(watchSound)
            }

            override fun onPart(part: Part, together: Boolean) = ifCurrent { Speaker.update { it.copy(part = part, together = together) } }

            override fun onClue(clue: Clue?) = ifCurrent {
                // It may have connected while this was on its way.
                Speaker.update { if (it.phase == Phase.CONNECTED || it.phase == Phase.OFF) it else it.copy(clue = clue) }
            }

            override fun onWaiting() = ifCurrent {
                rest()
                Speaker.update { it.copy(phase = Phase.WAITING, held = false, problem = null, buttonsWork = false, part = Part.BOTH, together = false, player = null, song = null, timeline = null) }
                show("Waiting for ${Speaker.state.laptop}")
            }

            override fun onStopped(reason: StopReason) = ifCurrent {
                if (reason == StopReason.REMOVED || reason == StopReason.UNKNOWN_KEY) store.remove(LaptopStore.encode(laptop.id))
                Speaker.update { it.copy(phase = Phase.OFF, problem = reason.name) }
                stopSelf()
            }
        }
        val network = LocalNetwork(this)
        mine = SpeakerClient(laptop, store.phoneId, name, Speaker.playout, listener, Speaker.volume, network::openSocket, waits = { Speaker.connectsItself }, around = network)
        val previous = client
        client = mine
        thread(name = "Network") {
            previous?.join()
            mine.run()
        }
    }

    /**
     * Gets ready to play, whatever the screen does. Someone who asked for it wants it now, but
     * connecting [byItself] must not interrupt music from another app. Then the person resumes.
     */
    private fun wakeUp(byItself: Boolean = false) {
        val busy = byItself && audio.isMusicActive
        if (!wakeLock.isHeld) {
            wakeLock.acquire()
            wifiLocks.forEach { it.acquire() }
            multicastLock.acquire()
        }
        if (Speaker.output == null) Speaker.output = AudioOutput(this, Speaker.playout)
        session.isActive = true
        if (busy) hold(true) else resume()
    }

    /** Lets go of everything that uses battery or keeps other apps from playing. */
    private fun rest() {
        Speaker.output?.stop()
        Speaker.output = null
        Speaker.playout.tone.boost = 0f // never start loud next time
        audio.abandonAudioFocusRequest(focus)
        session.isActive = false
        if (wakeLock.isHeld) {
            wakeLock.release()
            wifiLocks.forEach { it.release() }
            multicastLock.release()
        }
    }

    private fun post(action: () -> Unit) {
        main.post(action)
    }

    /** Goes quiet, or starts again. Sound keeps arriving, so it resumes at the right place. */
    private fun hold(held: Boolean) {
        Speaker.output?.held = held
        Speaker.update { it.copy(held = held) }
    }

    private fun resume() {
        hold(audio.requestAudioFocus(focus) != AudioManager.AUDIOFOCUS_REQUEST_GRANTED)
    }

    private fun show(text: String) {
        shown = text
        // Android 13 and later draw the buttons from this. Earlier ones use the notification's own.
        val playing = Speaker.playing
        val next = Speaker.state.player?.hasNext ?: true
        val previous = Speaker.state.player?.hasPrevious ?: true
        val line = Speaker.state.timeline?.takeIf { Speaker.state.phase == Phase.CONNECTED }
        val canSeek = line != null && Speaker.state.player?.canSeek == true
        val state = PlaybackState.Builder()
            .setState(if (playing) PlaybackState.STATE_PLAYING else PlaybackState.STATE_PAUSED, line?.at(System.nanoTime() / 1_000_000) ?: PlaybackState.PLAYBACK_POSITION_UNKNOWN, if (playing) line?.speed ?: 1f else 0f)
            .addCustomAction(ACTION_STOP, "Disconnect", R.drawable.ic_disconnect)
        val buttons = Speaker.state.buttonsWork
        if (buttons) state.setActions(
            PlaybackState.ACTION_PLAY or PlaybackState.ACTION_PAUSE or PlaybackState.ACTION_PLAY_PAUSE or
                (if (next) PlaybackState.ACTION_SKIP_TO_NEXT else 0L) or (if (previous) PlaybackState.ACTION_SKIP_TO_PREVIOUS else 0L) or
                (if (canSeek) PlaybackState.ACTION_SEEK_TO else 0L),
        )
        session.setPlaybackState(state.build())
        val song = Speaker.state.song?.takeIf { Speaker.state.phase == Phase.CONNECTED }
        val picture = cover.takeIf { song != null }
        val title = song?.title ?: text
        val below = song?.artist?.ifEmpty { null } ?: text
        val data = MediaMetadata.Builder().putString(MediaMetadata.METADATA_KEY_TITLE, title)
        if (song != null) data.putString(MediaMetadata.METADATA_KEY_ARTIST, below)
        if (picture != null) data.putBitmap(MediaMetadata.METADATA_KEY_ALBUM_ART, picture)
        if (line != null) data.putLong(MediaMetadata.METADATA_KEY_DURATION, line.durationMs)
        session.setMetadata(data.build())

        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val notification = Notification.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(song?.title ?: "Blue Speaker")
            .setContentText(below)
            .setLargeIcon(picture)
            .setContentIntent(open)
            .setOngoing(true)
        if (buttons) {
            if (previous) notification.addAction(action(R.drawable.ic_previous, "Previous", MediaButton.PREVIOUS.name))
            notification.addAction(action(if (playing) R.drawable.ic_pause else R.drawable.ic_play, "Play or pause", MediaButton.PLAY_PAUSE.name))
            if (next) notification.addAction(action(R.drawable.ic_next, "Next", MediaButton.NEXT.name))
        }
        notification.addAction(action(R.drawable.ic_disconnect, "Disconnect", ACTION_STOP))
        val style = Notification.MediaStyle().setMediaSession(session.sessionToken)
        val shownSmall = if (buttons) listOf(previous, true, next).count { it } else 1
        notification.setStyle(style.setShowActionsInCompactView(*IntArray(shownSmall) { it }))
        if (Build.VERSION.SDK_INT >= 29) {
            startForeground(1, notification.build(), ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK)
        } else {
            startForeground(1, notification.build())
        }
    }

    private fun action(icon: Int, name: String, action: String): Notification.Action {
        val intent = PendingIntent.getService(this, 1, Intent(this, SpeakerService::class.java).setAction(action), PendingIntent.FLAG_IMMUTABLE)
        return Notification.Action.Builder(Icon.createWithResource(this, icon), name, intent).build()
    }

    /** Keeps the play button on the lock screen in step with the sound. */
    private val watchSound = object : Runnable {
        private var last = ""
        private var lastSong: Song? = null
        override fun run() {
            val now = "${Speaker.playing} ${Speaker.state.player} ${Speaker.state.buttonsWork} ${Speaker.state.phase} ${Speaker.state.timeline}"
            val song = Speaker.state.song
            if ((now != last || song !== lastSong) && client != null) show(shown)
            last = now
            lastSong = song
            main.removeCallbacks(this) // so that asking for it early does not start a second round
            main.postDelayed(this, 500)
        }
    }

    private fun press(button: MediaButton) {
        // While the phone is quiet, play means: let me hear it again.
        if (button == MediaButton.PLAY_PAUSE && Speaker.state.held) resume() else client?.press(button)
    }

    override fun onDestroy() {
        client?.stop()
        client = null
        main.removeCallbacks(watchSound)
        rest()
        session.release()
        Speaker.endedAt = SystemClock.elapsedRealtime()
        unregisterReceiver(headphonesUnplugged)
        Speaker.update { it.copy(phase = Phase.OFF, held = false) }
        super.onDestroy()
    }

    companion object {
        private const val CHANNEL = "playing"
        private const val ACTION_CONNECT = "connect"
        private const val ACTION_JUMP = "jump"
        private const val ACTION_RESUME = "resume"
        private const val ACTION_STOP = "stop"

        /** The laptop to connect to. Kept here because a pairing key should not travel inside an Intent. */
        private var next: Laptop? = null

        fun connect(context: Context, laptop: Laptop) {
            next = laptop
            context.startForegroundService(Intent(context, SpeakerService::class.java).setAction(ACTION_CONNECT))
        }

        fun resume(context: Context) {
            context.startService(Intent(context, SpeakerService::class.java).setAction(ACTION_RESUME))
        }

        fun jump(context: Context, positionMs: Long) {
            if (Speaker.state.phase != Phase.CONNECTED) return
            context.startService(Intent(context, SpeakerService::class.java).setAction(ACTION_JUMP).putExtra("to", positionMs))
        }

        fun press(context: Context, button: String) {
            if (Speaker.state.phase != Phase.CONNECTED) return
            context.startService(Intent(context, SpeakerService::class.java).setAction(MediaButton.valueOf(button).name))
        }

        fun disconnect(context: Context) {
            context.stopService(Intent(context, SpeakerService::class.java))
        }
    }
}
