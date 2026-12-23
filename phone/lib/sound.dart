import 'dart:async';

import 'package:flutter/services.dart';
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
            if (widget.together) ...[
              const SizedBox(height: 10),
              _slider('Timing', '${signed(sound.earlierMs)} ms', sound.earlierMs, -60, 60, (value) => _setEarlier(value.round())),
              Text(
                'If the two phones sound like an echo, move this on one of them until it is gone.',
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

/// The phone's volume. Past 100 % the line turns into speaker holes: the phone then makes the
/// sound itself louder.
class VolumeControl extends StatefulWidget {
  const VolumeControl({super.key, required this.speaker});

  final Speaker speaker;

  @override
  State<VolumeControl> createState() => _VolumeControlState();
}

class _VolumeControlState extends State<VolumeControl> {
  late final Timer _refresh;
  int? _percent;
  bool _canGoLouder = true;
  bool _moving = false;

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
    final seen = WidgetsBinding.instance.lifecycleState;
    if (_moving || seen == AppLifecycleState.hidden || seen == AppLifecycleState.paused) return;
    final sound = await widget.speaker.sound();
    if (!mounted || _moving || (sound.volume == _percent && sound.canGoLouder == _canGoLouder)) return;
    setState(() {
      _percent = sound.volume;
      _canGoLouder = sound.canGoLouder;
    });
  }

  void _set(double value) {
    var percent = value.round();
    if ((percent - 100).abs() < 5) percent = 100; // easy to stop exactly at 100
    if (percent == _percent) return;
    if (percent == 100) HapticFeedback.selectionClick();
    setState(() => _percent = percent);
    widget.speaker.setVolume(percent);
  }

  @override
  Widget build(BuildContext context) {
    final percent = _percent ?? 0;
    final most = _canGoLouder ? 200 : 100;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Row(
          children: [
            Icon(percent == 0 ? Icons.volume_off_rounded : Icons.volume_up_rounded, color: Shade.paper, size: 24),
            Expanded(
              child: SliderTheme(
                data: SliderThemeData(
                  activeTrackColor: Shade.paper,
                  inactiveTrackColor: Shade.hole,
                  thumbColor: Shade.paper,
                  trackHeight: 6,
                  trackShape: _HolesPastFull(louder: _canGoLouder),
                  overlayShape: const RoundSliderOverlayShape(overlayRadius: 22),
                ),
                child: Slider(
                  padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 14),
                  value: percent.clamp(0, most).toDouble(),
                  max: most.toDouble(),
                  semanticFormatterCallback: (_) => 'Volume $percent %',
                  onChangeStart: (_) => _moving = true,
                  onChangeEnd: (_) => _moving = false,
                  onChanged: _percent == null ? null : _set,
                ),
              ),
            ),
            ConstrainedBox(
              constraints: const BoxConstraints(minWidth: 52),
              child: Text(
                _percent == null ? '' : '$percent %',
                textAlign: TextAlign.right,
                style: Lettering.strong.copyWith(fontFeatures: const [FontFeature.tabularFigures()]),
              ),
            ),
          ],
        ),
        if (percent > 100 || !_canGoLouder)
          Text(
            _canGoLouder
                ? 'Extra loud. If it sounds rough, turn it down a little.'
                : 'Extra loudness works only on the phone\u2019s own speaker.',
            style: Lettering.body.copyWith(fontSize: 15),
          ),
      ],
    );
  }
}

class _HolesPastFull extends SliderTrackShape with BaseSliderTrackShape {
  const _HolesPastFull({required this.louder});

  /// Whether the slider goes to 200 % instead of 100 %.
  final bool louder;

  static const _holes = 9;

  @override
  void paint(
    PaintingContext context,
    Offset offset, {
    required RenderBox parentBox,
    required SliderThemeData sliderTheme,
    required Animation<double> enableAnimation,
    required Offset thumbCenter,
    Offset? secondaryOffset,
    bool isEnabled = false,
    bool isDiscrete = false,
    required TextDirection textDirection,
  }) {
    final track = getPreferredRect(parentBox: parentBox, offset: offset, sliderTheme: sliderTheme);
    final on = Paint()..color = sliderTheme.activeTrackColor!;
    final off = Paint()..color = sliderTheme.inactiveTrackColor!;
    final full = louder ? track.center.dx : track.right;
    final canvas = context.canvas;
    void line(double from, double to, Paint paint) {
      if (to > from) canvas.drawRRect(RRect.fromLTRBR(from, track.top, to, track.bottom, const Radius.circular(3)), paint);
    }

    line(track.left, full, off);
    line(track.left, thumbCenter.dx < full ? thumbCenter.dx : full, on);
    if (!louder) return;
    final step = (track.right - full) / _holes;
    for (var i = 1; i <= _holes; i++) {
      final x = full + i * step;
      canvas.drawCircle(Offset(x, track.center.dy), 2.5 + 2.5 * i / _holes, x <= thumbCenter.dx ? on : off);
    }
  }
}
