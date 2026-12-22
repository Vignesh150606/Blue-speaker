import 'dart:async';

import 'package:material_ui/material_ui.dart';

import 'speaker.dart';
import 'style.dart';

Future<void> showSoundSettings(BuildContext context, Speaker speaker) => showModalBottomSheet(
  context: context,
  isScrollControlled: true,
  showDragHandle: true,
  backgroundColor: Shade.hole,
  builder: (_) => SoundSettings(speaker: speaker),
);

/// Volume, bass and treble. Every change is heard at once.
class SoundSettings extends StatefulWidget {
  const SoundSettings({super.key, required this.speaker});

  final Speaker speaker;

  @override
  State<SoundSettings> createState() => _SoundSettingsState();
}

class _SoundSettingsState extends State<SoundSettings> {
  static const _most = 8;

  Sound? _sound;
  bool _moving = false;
  late final Timer _refresh;

  @override
  void initState() {
    super.initState();
    _read();
    // The laptop and the phone's own buttons change the volume too.
    _refresh = Timer.periodic(const Duration(milliseconds: 400), (_) => _read());
  }

  @override
  void dispose() {
    _refresh.cancel();
    super.dispose();
  }

  Future<void> _read() async {
    if (_moving) return;
    final sound = await widget.speaker.sound();
    if (mounted && !_moving && sound != _sound) setState(() => _sound = sound);
  }

  void _setVolume(double value) {
    final now = _sound!;
    var percent = value.round();
    if ((percent - 100).abs() < 5) percent = 100; // easy to stop exactly at 100
    if (percent == now.volume) return;
    setState(() => _sound = (volume: percent, bass: now.bass, treble: now.treble, canGoLouder: now.canGoLouder));
    widget.speaker.setVolume(percent);
  }

  void _setTone({int? bass, int? treble}) {
    final now = _sound!;
    final next = (volume: now.volume, bass: bass ?? now.bass, treble: treble ?? now.treble, canGoLouder: now.canGoLouder);
    if (next == now) return;
    setState(() => _sound = next);
    widget.speaker.setTone(bass: next.bass, treble: next.treble);
  }

  @override
  Widget build(BuildContext context) {
    final sound = _sound;
    if (sound == null) return const SizedBox(height: 320);
    String signed(int value) => value > 0 ? '+$value' : '$value'.replaceFirst('-', '\u2212');
    return SafeArea(
      child: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(24, 0, 24, 16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            Semantics(header: true, child: const Text('Sound', style: Lettering.title)),
            const SizedBox(height: 18),
            _slider('Volume', '${sound.volume} %', sound.volume, 0, sound.canGoLouder ? 200 : 100, _setVolume),
            Text(
              !sound.canGoLouder
                  ? 'Extra loudness works only on the phone\u2019s own speaker.'
                  : sound.volume > 100
                  ? 'Extra loud. If it sounds rough, turn it down a little.'
                  : 'Go past 100 % for quiet videos.',
              style: Lettering.body.copyWith(fontSize: 15),
            ),
            const SizedBox(height: 18),
            _slider('Bass', signed(sound.bass), sound.bass, -_most, _most, (value) => _setTone(bass: value.round())),
            _slider('Treble', signed(sound.treble), sound.treble, -_most, _most, (value) => _setTone(treble: value.round())),
            Center(
              child: TextButton(
                onPressed: sound.bass == 0 && sound.treble == 0 ? null : () => _setTone(bass: 0, treble: 0),
                child: const Text('Reset bass and treble'),
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _slider(String name, String shown, int value, int least, int most, ValueChanged<double> onChanged) => Column(
    children: [
      Row(
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        children: [
          Flexible(child: Text(name, style: Lettering.strong)),
          Text(shown, style: Lettering.body),
        ],
      ),
      SliderTheme(
        data: const SliderThemeData(
          activeTrackColor: Shade.paper,
          inactiveTrackColor: Shade.grille,
          thumbColor: Shade.paper,
          overlayShape: RoundSliderOverlayShape(overlayRadius: 22),
        ),
        child: Slider(
          padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 12),
          value: value.clamp(least, most).toDouble(),
          min: least.toDouble(),
          max: most.toDouble(),
          semanticFormatterCallback: (_) => '$name $shown',
          onChangeStart: (_) => _moving = true,
          onChangeEnd: (_) => _moving = false,
          onChanged: onChanged,
        ),
      ),
    ],
  );
}
