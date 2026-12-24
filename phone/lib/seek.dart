import 'dart:async';

import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import 'speaker.dart';
import 'style.dart';

/// Shows where the song is, and jumps to where the thumb is let go.
class SeekBar extends StatefulWidget {
  const SeekBar({super.key, required this.timeline, required this.title, required this.onJump});

  final Timeline timeline;

  /// Only to notice another song.
  final String? title;
  final ValueChanged<Duration> onJump;

  @override
  State<SeekBar> createState() => _SeekBarState();
}

class _SeekBarState extends State<SeekBar> {
  late Timeline _timeline = widget.timeline;
  Timer? _timer;

  /// Where the thumb is held, in milliseconds.
  double? _held;

  /// Another song began under the finger, so letting go must not move that one.
  bool _dropped = false;

  @override
  void initState() {
    super.initState();
    _tick();
  }

  @override
  void didUpdateWidget(SeekBar old) {
    super.didUpdateWidget(old);
    if (widget.timeline == old.timeline) return;
    if (_held != null && (widget.title != old.title || widget.timeline.duration != old.timeline.duration)) {
      _held = null;
      _dropped = true;
    }
    _timeline = widget.timeline;
    _tick();
  }

  void _tick() {
    _timer?.cancel();
    if (_timeline.speed > 0) _timer = Timer.periodic(const Duration(milliseconds: 250), (_) => setState(() {}));
  }

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  void _letGo(double value) {
    if (_dropped) {
      _dropped = false;
      return;
    }
    final to = Duration(milliseconds: value.round());
    HapticFeedback.selectionClick();
    widget.onJump(to);
    setState(() {
      _held = null;
      _timeline = _timeline.from(to); // until the laptop answers
    });
  }

  @override
  Widget build(BuildContext context) {
    final most = _timeline.duration.inMilliseconds.toDouble();
    final value = (_held ?? _timeline.now.inMilliseconds.toDouble()).clamp(0.0, most);
    final shown = Duration(milliseconds: value.round());
    final style = Lettering.body.copyWith(fontSize: 15, fontFeatures: const [FontFeature.tabularFigures()]);
    return Row(
      children: [
        ExcludeSemantics(child: Text(clockTime(shown), style: style)),
        Expanded(
          child: SliderTheme(
            data: SliderThemeData(
              activeTrackColor: Shade.paper,
              inactiveTrackColor: Shade.hole,
              disabledActiveTrackColor: Shade.paper,
              disabledInactiveTrackColor: Shade.hole,
              thumbColor: Shade.paper,
              trackHeight: 6,
              // A player that cannot jump gets a line to look at, without a thumb to pull.
              thumbShape: RoundSliderThumbShape(enabledThumbRadius: 8, disabledThumbRadius: 0),
              overlayShape: const RoundSliderOverlayShape(overlayRadius: 22),
            ),
            child: Slider(
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 14),
              value: value,
              max: most,
              semanticFormatterCallback: (value) =>
                  '${clockTime(Duration(milliseconds: value.round()))} of ${clockTime(_timeline.duration)}',
              onChangeStart: _timeline.canSeek ? (_) => _dropped = false : null,
              onChanged: _timeline.canSeek
                  ? (value) {
                      if (!_dropped) setState(() => _held = value);
                    }
                  : null,
              onChangeEnd: _timeline.canSeek ? _letGo : null,
            ),
          ),
        ),
        ExcludeSemantics(child: Text(clockTime(_timeline.duration), style: style)),
      ],
    );
  }
}

/// 3:07, or 1:02:45 from an hour on.
String clockTime(Duration time) {
  String two(int number) => number.toString().padLeft(2, '0');
  final minutes = time.inMinutes % 60, seconds = two(time.inSeconds % 60);
  return time.inHours > 0 ? '${time.inHours}:${two(minutes)}:$seconds' : '$minutes:$seconds';
}
