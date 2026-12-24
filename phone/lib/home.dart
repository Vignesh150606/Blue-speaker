import 'dart:async';
import 'dart:math';

import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import 'grille.dart';
import 'scan.dart';
import 'seek.dart';
import 'sound.dart';
import 'speaker.dart';
import 'style.dart';

const websiteAddress = 'blue-speaker.vercel.app';

class HomeScreen extends StatefulWidget {
  const HomeScreen({super.key, required this.speaker});

  final Speaker speaker;

  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  late final AppLifecycleListener _lifecycle;
  StreamSubscription<SpeakerState>? _states;
  StreamSubscription<Meter>? _meterReadings;
  SpeakerState _state = const SpeakerState();
  Mode _mode = Mode.video;
  bool _connectsItself = false;
  List<Laptop>? _laptops;
  double _level = 0;
  final _delayMs = ValueNotifier<int?>(null);
  final _playing = ValueNotifier(false);
  bool _visible = true;

  @override
  void initState() {
    super.initState();
    _lifecycle = AppLifecycleListener(onShow: () => _setVisible(true), onHide: () => _setVisible(false));
    _states = widget.speaker.states.listen((state) {
      // The sound settings make no sense without a laptop.
      if (mounted && _state.phase == Phase.connected && state.phase != Phase.connected) {
        Navigator.of(context).popUntil((route) => route.isFirst);
      }
      setState(() => _state = state);
      _readMeter();
      _loadLaptops();
    });
    _loadLaptops();
    widget.speaker.connectsItself().then((on) => mounted ? setState(() => _connectsItself = on) : null);
    widget.speaker.mode().then((mode) => mounted ? setState(() => _mode = mode) : null);
  }

  void _setVisible(bool visible) {
    _visible = visible;
    _readMeter();
  }

  /// Watches the loudness only while someone can see it.
  void _readMeter() {
    if (_visible && _state.phase == Phase.connected) {
      _meterReadings ??= widget.speaker.meter.listen((meter) {
        _level = meter.level;
        _playing.value = meter.playing;
        // Rounded and smoothed, because a number that flickers cannot be read.
        final old = _delayMs.value;
        final smooth = old == null ? meter.delayMs : old + ((meter.delayMs - old) * 0.05).round();
        if (old == null || (smooth - old).abs() >= 1) _delayMs.value = smooth;
      });
    } else {
      _meterReadings?.cancel();
      _meterReadings = null;
      _level = 0;
      _delayMs.value = null;
      if (_state.phase != Phase.connected) _playing.value = false;
    }
  }

  Future<void> _loadLaptops() async {
    final laptops = await widget.speaker.laptops();
    if (mounted) setState(() => _laptops = laptops);
  }

  @override
  void dispose() {
    _lifecycle.dispose();
    _states?.cancel();
    _meterReadings?.cancel();
    _delayMs.dispose();
    _playing.dispose();
    super.dispose();
  }

  void _scan() => Navigator.push(context, MaterialPageRoute<void>(builder: (_) => ScanScreen(speaker: widget.speaker)));

  Future<void> _forget(Laptop laptop) async {
    final sure = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        backgroundColor: Shade.paper,
        title: Text('Forget ${laptop.name}?', style: Lettering.strong.copyWith(color: Shade.text, fontSize: 20)),
        content: Text('To use it again, scan its code.', style: Lettering.body.copyWith(color: Shade.text)),
        actions: [
          TextButton(
            style: TextButton.styleFrom(foregroundColor: Shade.text),
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Keep'),
          ),
          TextButton(
            style: TextButton.styleFrom(foregroundColor: Shade.grille),
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Forget'),
          ),
        ],
      ),
    );
    if (sure != true) return;
    await widget.speaker.forget(laptop.id);
    await _loadLaptops();
  }

  @override
  Widget build(BuildContext context) {
    final phase = _state.phase;
    final part = phase == Phase.connected ? _state.part : Part.both;
    Widget grille({required bool upright}) => ValueListenableBuilder(
      valueListenable: _playing,
      builder: (_, playing, _) => Grille(
        level: phase == Phase.connected ? () => _level : null,
        searching: phase == Phase.searching || phase == Phase.reconnecting,
        asleep: phase == Phase.connected && (_state.held || !playing),
        part: part,
        upright: upright,
      ),
    );
    final controls = switch (phase) {
      Phase.connected => _Playing(
        speaker: widget.speaker,
        state: _state,
        mode: _mode,
        delayMs: _delayMs,
        playing: _playing,
        onPress: widget.speaker.press,
        onMode: (mode) {
          setState(() => _mode = mode);
          widget.speaker.setMode(mode);
        },
        onResume: widget.speaker.resume,
        onSound: () => showSoundSettings(context, widget.speaker, together: _state.part != Part.both),
        onDisconnect: widget.speaker.disconnect,
      ),
      Phase.waiting => _Waiting(laptop: _state.laptop, onStop: widget.speaker.disconnect),
      Phase.searching || Phase.reconnecting => _Searching(key: ValueKey(phase), state: _state, onCancel: widget.speaker.disconnect),
      Phase.off => _Off(
        problem: _state.problem,
        connectsItself: _connectsItself,
        onConnectsItself: (on) {
          setState(() => _connectsItself = on);
          widget.speaker.setConnectsItself(on);
        },
        laptop: _state.laptop,
        laptops: _laptops,
        onScan: _scan,
        onConnect: (laptop) => widget.speaker.connect(laptop.id),
        onForget: _forget,
      ),
    };

    return Scaffold(
      body: LayoutBuilder(
        builder: (context, box) {
          final padded = SafeArea(
            top: false,
            child: Padding(padding: const EdgeInsets.fromLTRB(24, 0, 24, 20), child: controls),
          );
          if (box.maxWidth > box.maxHeight) {
            final picture = SizedBox(width: box.maxHeight, child: grille(upright: false));
            return Row(
              children: [
                if (part != Part.left) picture,
                Expanded(
                  child: Center(
                    child: SingleChildScrollView(
                      child: Padding(padding: const EdgeInsets.symmetric(vertical: 16), child: padded),
                    ),
                  ),
                ),
                if (part == Part.left) picture, // the second phone lies on that side
              ],
            );
          }
          // Leave room for the controls, and for large text.
          final share = MediaQuery.textScalerOf(context).scale(1) > 1.2
              ? 0.3
              : phase == Phase.connected
              ? (_state.timeline == null ? 0.45 : 0.39)
              : 0.54;
          return SingleChildScrollView(
            child: ConstrainedBox(
              constraints: BoxConstraints(minHeight: box.maxHeight),
              child: Column(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  SizedBox(height: min(box.maxHeight * share, box.maxWidth * 1.11), width: box.maxWidth, child: grille(upright: true)),
                  const SizedBox(height: 24),
                  padded,
                ],
              ),
            ),
          );
        },
      ),
    );
  }
}

class _Off extends StatelessWidget {
  const _Off({
    required this.problem,
    required this.connectsItself,
    required this.onConnectsItself,
    required this.laptop,
    required this.laptops,
    required this.onScan,
    required this.onConnect,
    required this.onForget,
  });

  final Problem? problem;
  final bool connectsItself;
  final ValueChanged<bool> onConnectsItself;
  final String laptop;
  final List<Laptop>? laptops;
  final VoidCallback onScan;
  final ValueChanged<Laptop> onConnect;
  final ValueChanged<Laptop> onForget;

  (String, String) get _words => switch (problem) {
    null when laptops?.isEmpty ?? true => ('Make this phone your laptop\u2019s speaker', 'Open Blue Speaker on your laptop, then scan the code it shows.'),
    null => ('Choose a laptop', 'Blue Speaker has to be open on it.'),
    Problem.notFound => (
      'Could not find $laptop',
      'Check that Blue Speaker is open on the laptop and that both are on the same Wi-Fi. '
          'College and caf\u00e9 Wi-Fi often keeps devices apart. If so, connect the laptop to this phone\u2019s hotspot.',
    ),
    Problem.laptopQuit => ('Blue Speaker closed on $laptop', 'Open it there to play again.'),
    Problem.laptopDisconnected => ('$laptop disconnected', 'Choose it below to play again.'),
    Problem.anotherPhone => ('Another phone took over', 'To use both together, switch on two phones in the laptop app.'),
    Problem.removed || Problem.unknownKey => ('$laptop forgot this phone', 'Scan its code to connect again.'),
    Problem.laptopIsNewer => ('Update this app', '$laptop has a newer Blue Speaker. Get the update from $websiteAddress.'),
    Problem.laptopIsOlder => ('Update the laptop', '$laptop has an older Blue Speaker. Get the update from $websiteAddress.'),
  };

  @override
  Widget build(BuildContext context) {
    final (title, body) = _words;
    final known = laptops ?? const [];
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        _Title(title),
        const SizedBox(height: 10),
        Text(body, style: Lettering.body),
        const SizedBox(height: 20),
        for (final item in known) _LaptopRow(laptop: item, onConnect: () => onConnect(item), onForget: () => onForget(item)),
        if (known.isNotEmpty) ...[
          DecoratedBox(
            decoration: const BoxDecoration(
              border: Border(top: BorderSide(color: Shade.hole)),
            ),
            child: SwitchListTile(
              value: connectsItself,
              onChanged: onConnectsItself,
              contentPadding: const EdgeInsets.symmetric(vertical: 6),
              activeTrackColor: Shade.paper,
              activeThumbColor: Shade.grille,
              inactiveTrackColor: Shade.hole,
              inactiveThumbColor: Shade.felt,
              trackOutlineColor: const WidgetStatePropertyAll(Colors.transparent),
              title: const Text('Connect by itself', style: Lettering.strong),
              subtitle: Text('When you open this app, and when ${known.first.name} comes back.', style: Lettering.body.copyWith(fontSize: 15)),
            ),
          ),
          const SizedBox(height: 12),
        ],
        FilledButton(onPressed: onScan, child: Text(known.isEmpty ? 'Scan code' : 'Scan another laptop')),
        if (known.isEmpty) ...[const SizedBox(height: 14), Text('Get the laptop app at $websiteAddress', style: Lettering.body.copyWith(fontSize: 15))],
      ],
    );
  }
}

class _Title extends StatelessWidget {
  const _Title(this.text);

  final String text;

  @override
  Widget build(BuildContext context) => Semantics(
    header: true,
    liveRegion: true,
    child: Text(
      text,
      style: Lettering.title,
      // Already large. Growing it as much as the other text would break names in the middle.
      textScaler: MediaQuery.textScalerOf(context).clamp(maxScaleFactor: 1.15),
    ),
  );
}

class _LaptopRow extends StatelessWidget {
  const _LaptopRow({required this.laptop, required this.onConnect, required this.onForget});

  final Laptop laptop;
  final VoidCallback onConnect;
  final VoidCallback onForget;

  @override
  Widget build(BuildContext context) => DecoratedBox(
    decoration: const BoxDecoration(
      border: Border(top: BorderSide(color: Shade.hole)),
    ),
    child: Row(
      children: [
        Expanded(
          child: InkWell(
            onTap: onConnect,
            child: Padding(
              padding: const EdgeInsets.symmetric(vertical: 18),
              child: Text(laptop.name, style: Lettering.strong.copyWith(fontSize: 19), overflow: TextOverflow.ellipsis),
            ),
          ),
        ),
        TextButton(
          onPressed: onForget,
          style: TextButton.styleFrom(foregroundColor: Shade.felt),
          child: Text('Forget', semanticsLabel: 'Forget ${laptop.name}'),
        ),
      ],
    ),
  );
}

class _Waiting extends StatelessWidget {
  const _Waiting({required this.laptop, required this.onStop});

  final String laptop;
  final VoidCallback onStop;

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      _Title('Waiting for $laptop'),
      const SizedBox(height: 10),
      const Text(
        'Open Blue Speaker on the laptop and it plays here again. '
        'You can leave this app. If your phone is asleep, wake it to connect.',
        style: Lettering.body,
      ),
      const SizedBox(height: 24),
      FilledButton(onPressed: onStop, child: const Text('Stop waiting')),
    ],
  );
}

class _Searching extends StatefulWidget {
  const _Searching({super.key, required this.state, required this.onCancel});

  final SpeakerState state;
  final VoidCallback onCancel;

  @override
  State<_Searching> createState() => _SearchingState();
}

class _SearchingState extends State<_Searching> {
  late final Timer _timer;
  bool _slow = false;

  @override
  void initState() {
    super.initState();
    _timer = Timer(const Duration(seconds: 8), () => setState(() => _slow = true));
  }

  @override
  void dispose() {
    _timer.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final again = widget.state.phase == Phase.reconnecting;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        _Title(again ? 'Reconnecting to ${widget.state.laptop}' : 'Looking for ${widget.state.laptop}'),
        const SizedBox(height: 10),
        Text(
          _slow
              ? 'Still looking. If this is college or caf\u00e9 Wi-Fi, connect the laptop to this phone\u2019s hotspot instead.'
              : 'This usually takes a second or two.',
          style: Lettering.body,
        ),
        const SizedBox(height: 24),
        FilledButton(onPressed: widget.onCancel, child: const Text('Cancel')),
      ],
    );
  }
}

class _Playing extends StatelessWidget {
  const _Playing({
    required this.speaker,
    required this.state,
    required this.mode,
    required this.delayMs,
    required this.playing,
    required this.onPress,
    required this.onMode,
    required this.onResume,
    required this.onSound,
    required this.onDisconnect,
  });

  final Speaker speaker;
  final SpeakerState state;
  final Mode mode;
  final ValueNotifier<int?> delayMs;
  final ValueNotifier<bool> playing;
  final ValueChanged<MediaButton> onPress;
  final ValueChanged<Mode> onMode;
  final VoidCallback onResume;
  final VoidCallback onSound;
  final VoidCallback onDisconnect;

  @override
  Widget build(BuildContext context) {
    final song = state.song;
    final line = state.timeline;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        ValueListenableBuilder(
          valueListenable: playing,
          builder: (_, on, _) {
            final lit = on && !state.held;
            final name = song == null ? '' : ' ${state.laptop}'; // otherwise it is the title below
            return Row(
              children: [
                AnimatedContainer(
                  duration: const Duration(milliseconds: 200),
                  width: 12,
                  height: 12,
                  decoration: BoxDecoration(color: lit ? Shade.lamp : Shade.hole, shape: BoxShape.circle),
                ),
                const SizedBox(width: 10),
                Flexible(
                  child: Text(
                    state.held
                        ? 'Paused on this phone'
                        : switch (state.part) {
                            Part.both => lit ? 'Playing sound from$name' : 'Ready for sound from$name',
                            Part.left => lit ? 'Playing the left side from$name' : 'Ready for the left side from$name',
                            Part.right => lit ? 'Playing the right side from$name' : 'Ready for the right side from$name',
                          },
                    style: Lettering.body,
                  ),
                ),
              ],
            );
          },
        ),
        SizedBox(height: song == null ? 6 : 14),
        if (song == null) _Title(state.laptop) else _SongTitle(song),
        const SizedBox(height: 8),
        if (state.held)
          const Text('Another app, a call or unplugged headphones paused it.', style: Lettering.body)
        else
          ValueListenableBuilder(
            valueListenable: delayMs,
            builder: (_, ms, _) => Text(ms == null ? '' : 'About $ms ms behind the laptop', style: Lettering.body),
          ),
        SizedBox(height: line == null || state.held ? 20 : 6),
        if (state.held)
          FilledButton(onPressed: onResume, child: const Text('Resume'))
        else ...[
          if (line != null) ...[SeekBar(timeline: line, title: song?.title, onJump: speaker.jump), const SizedBox(height: 6)],
          if (state.buttonsWork) ...[_Buttons(state: state, playing: playing, onPress: onPress), const SizedBox(height: 12)],
          VolumeControl(speaker: speaker),
          const SizedBox(height: 12),
          _ModeSwitch(mode: mode, onMode: onMode),
        ],
        const SizedBox(height: 10),
        Center(
          child: Wrap(
            spacing: 28,
            children: [
              TextButton(onPressed: onSound, child: const Text('Sound')),
              TextButton(onPressed: onDisconnect, child: const Text('Disconnect')),
            ],
          ),
        ),
      ],
    );
  }
}

/// The cover with the title and artist beside it.
class _SongTitle extends StatelessWidget {
  const _SongTitle(this.song);

  final Song song;

  @override
  Widget build(BuildContext context) {
    const side = 88.0;
    final cover = song.cover;
    return AnimatedSwitcher(
      duration: MediaQuery.disableAnimationsOf(context) ? Duration.zero : const Duration(milliseconds: 250),
      child: Row(
        key: ValueKey((song.title, song.artist)),
        children: [
          ClipRRect(
            borderRadius: BorderRadius.circular(8),
            child: Container(
              width: side,
              height: side,
              color: Shade.hole,
              child: cover == null
                  ? const Icon(Icons.music_note, color: Shade.felt, size: 36)
                  : Image.memory(
                      cover,
                      fit: BoxFit.cover,
                      gaplessPlayback: true,
                      excludeFromSemantics: true,
                      errorBuilder: (_, _, _) => const Icon(Icons.music_note, color: Shade.felt, size: 36),
                    ),
            ),
          ),
          const SizedBox(width: 16),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Semantics(
                  header: true,
                  child: Text(
                    song.title,
                    maxLines: 2,
                    overflow: TextOverflow.ellipsis,
                    // Taller lines than the other titles: a song may be named in any script.
                    style: Lettering.title.copyWith(fontSize: 22, height: 1.25),
                    textScaler: MediaQuery.textScalerOf(context).clamp(maxScaleFactor: 1.15),
                  ),
                ),
                if (song.artist.isNotEmpty) ...[
                  const SizedBox(height: 2),
                  Text(song.artist, maxLines: 1, overflow: TextOverflow.ellipsis, style: Lettering.body),
                ],
              ],
            ),
          ),
        ],
      ),
    );
  }
}

/// Controls whatever the laptop is playing. A button the player would ignore is turned off.
class _Buttons extends StatelessWidget {
  const _Buttons({required this.state, required this.playing, required this.onPress});

  final SpeakerState state;
  final ValueNotifier<bool> playing;
  final ValueChanged<MediaButton> onPress;

  @override
  Widget build(BuildContext context) {
    Widget button(IconData icon, String name, MediaButton button, {double size = 60, bool main = false, bool works = true}) => IconButton(
      tooltip: name,
      onPressed: works
          ? () {
              HapticFeedback.selectionClick();
              onPress(button);
            }
          : null,
      iconSize: size * 0.55,
      style: IconButton.styleFrom(
        fixedSize: Size.square(size),
        backgroundColor: main ? Shade.paper : Shade.hole,
        foregroundColor: main ? Shade.text : Shade.paper,
        disabledBackgroundColor: Colors.transparent,
        disabledForegroundColor: Shade.paper.withValues(alpha: 0.35),
      ),
      icon: Icon(icon),
    );
    return Row(
      mainAxisAlignment: MainAxisAlignment.center,
      children: [
        button(Icons.skip_previous_rounded, 'Previous', MediaButton.previous, works: state.hasPrevious),
        const SizedBox(width: 20),
        ValueListenableBuilder(
          valueListenable: playing,
          builder: (_, on, _) =>
              button(on ? Icons.pause_rounded : Icons.play_arrow_rounded, on ? 'Pause' : 'Play', MediaButton.playPause, size: 76, main: true),
        ),
        const SizedBox(width: 20),
        button(Icons.skip_next_rounded, 'Next', MediaButton.next, works: state.hasNext),
      ],
    );
  }
}

/// Two choices that say what they are good for, instead of a buffer size in milliseconds.
class _ModeSwitch extends StatelessWidget {
  const _ModeSwitch({required this.mode, required this.onMode});

  final Mode mode;
  final ValueChanged<Mode> onMode;

  @override
  Widget build(BuildContext context) => Container(
    decoration: BoxDecoration(color: Shade.hole, borderRadius: BorderRadius.circular(10)),
    padding: const EdgeInsets.all(4),
    child: Row(
      children: [
        for (final (value, name, detail) in const [(Mode.video, 'Video', 'Less delay'), (Mode.music, 'Music', 'Fewer gaps')])
          Expanded(
            child: Semantics(
              selected: value == mode,
              button: true,
              child: GestureDetector(
                behavior: HitTestBehavior.opaque,
                onTap: () => onMode(value),
                child: AnimatedContainer(
                  duration: const Duration(milliseconds: 160),
                  padding: const EdgeInsets.symmetric(vertical: 10),
                  decoration: BoxDecoration(color: value == mode ? Shade.paper : Shade.hole, borderRadius: BorderRadius.circular(7)),
                  child: Column(
                    children: [
                      Text(name, style: Lettering.strong.copyWith(color: value == mode ? Shade.text : Shade.paper)),
                      Text(detail, style: Lettering.body.copyWith(fontSize: 14, color: value == mode ? Shade.text : Shade.felt)),
                    ],
                  ),
                ),
              ),
            ),
          ),
      ],
    ),
  );
}
