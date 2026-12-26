import 'dart:async';

import 'package:material_ui/material_ui.dart';

import 'speaker.dart';
import 'style.dart';

/// With [together], also offers what matters while two phones play.
Future<void> showSoundSettings(BuildContext context, Speaker speaker, {required bool together}) => showModalBottomSheet(
  context: context,
  isScrollControlled: true,
  showDragHandle: true,
  backgroundColor: Shade.hole,
  builder: (_) => SoundSettings(speaker: speaker, together: together),
);

/// Bass and treble, and timing for two phones. Every change is heard at once.
class SoundSettings extends StatefulWidget {
  const SoundSettings({super.key, required this.speaker, required this.together});

  final Speaker speaker;
  final bool together;

  @override
  State<SoundSettings> createState() => _SoundSettingsState();
}

class _SoundSettingsState extends State<SoundSettings> {
  static const _most = 8;

  Sound? _sound;

  @override
  void initState() {
    super.initState();
    _read();
  }

  Future<void> _read() async {
    final sound = await widget.speaker.sound();
    if (mounted) setState(() => _sound = sound);
  }

  void _setTone({int? bass, int? treble}) {
    final before = _sound!;
    _change(bass: bass, treble: treble);
    if (_sound != before) widget.speaker.setTone(bass: _sound!.bass, treble: _sound!.treble);
  }

  void _setEarlier(int ms) {
    if (ms == _sound!.earlierMs) return;
    _change(earlierMs: ms);
    widget.speaker.setEarlier(ms);
  }

  void _change({int? bass, int? treble, int? earlierMs}) {
    final now = _sound!;
    setState(
      () => _sound = (
        volume: now.volume,
        bass: bass ?? now.bass,
        treble: treble ?? now.treble,
        canGoLouder: now.canGoLouder,
        earlierMs: earlierMs ?? now.earlierMs,
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final sound = _sound;
    if (sound == null) return const SizedBox(height: 240);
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
            _slider('Bass', signed(sound.bass), sound.bass, -_most, _most, (value) => _setTone(bass: value.round())),
            _slider('Treble', signed(sound.treble), sound.treble, -_most, _most, (value) => _setTone(treble: value.round())),
            Center(
              child: TextButton(
                onPressed: sound.bass == 0 && sound.treble == 0 ? null : () => _setTone(bass: 0, treble: 0),
                child: const Text('Reset bass and treble'),
              ),
            ),
            Text(
              sound.canGoLouder
                  ? 'Past 100 % the phone makes the sound itself louder. If that sounds rough, turn it down a little.'
                  : 'The volume goes past 100 % only on the phone\u2019s own speaker, not on headphones.',
              style: Lettering.body.copyWith(fontSize: 15),
            ),
            if (widget.together) ...[
              const SizedBox(height: 10),
              _slider('Timing', '${signed(sound.earlierMs)} ms', sound.earlierMs, -60, 60, (value) => _setEarlier(value.round())),
              Text(
                'If your phones sound like an echo, move this on one of them until it is gone.',
                style: Lettering.body.copyWith(fontSize: 15),
              ),
            ],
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
          onChanged: onChanged,
        ),
      ),
    ],
  );
}
