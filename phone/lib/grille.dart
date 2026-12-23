import 'dart:math';

import 'package:flutter/scheduler.dart';
import 'package:material_ui/material_ui.dart';

import 'speaker.dart';
import 'style.dart';

/// A round speaker grille. Its holes open with the sound, and the sound spreads outwards
/// from the middle. While two phones play, each shows one half, cut at the inner edge of the
/// phone, so that two phones side by side make one large speaker.
class Grille extends StatefulWidget {
  const Grille({super.key, this.level, this.searching = false, this.asleep = false, this.part = Part.both, this.upright = true});

  /// Loudness now, from 0 to 1. Null means the grille is at rest.
  final ValueGetter<double>? level;

  /// Sends a slow ripple outwards while looking for the laptop.
  final bool searching;

  /// Nothing is playing, so the holes close almost completely.
  final bool asleep;
  final Part part;

  /// Upright, the grille is wider than the phone, as if the phone were a piece cut from a speaker.
  final bool upright;

  @override
  State<Grille> createState() => _GrilleState();
}

class _GrilleState extends State<Grille> with SingleTickerProviderStateMixin {
  static const _frame = Duration(milliseconds: 33);
  late final Ticker _ticker = createTicker(_onTick);
  final _wave = _Wave();
  Duration _last = Duration.zero;

  bool get _moving => widget.level != null || widget.searching;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _startOrStop();
  }

  @override
  void didUpdateWidget(Grille old) {
    super.didUpdateWidget(old);
    _startOrStop();
  }

  void _startOrStop() {
    final still = MediaQuery.disableAnimationsOf(context);
    if (_moving && !still && !_ticker.isActive) {
      _last = Duration.zero;
      _ticker.start();
    }
    if (still) _ticker.stop();
  }

  void _onTick(Duration now) {
    if (now - _last < _frame) return;
    _last = now;
    final double value;
    if (widget.level != null) {
      // Ears hear loudness roughly this way: quiet sounds should still be visible.
      value = sqrt(widget.level!().clamp(0, 0.5) * 2);
    } else if (widget.searching) {
      value = max(0, sin(now.inMilliseconds / 1800 * 2 * pi)) * 0.5;
    } else {
      value = 0;
    }
    _wave.add(value);
    if (!_moving && _wave.isFlat) _ticker.stop();
  }

  @override
  void dispose() {
    _ticker.dispose();
    _wave.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final still = MediaQuery.disableAnimationsOf(context);
    Widget eased(double end, Widget Function(double) builder) => TweenAnimationBuilder(
      tween: Tween<double>(end: end),
      duration: still ? Duration.zero : const Duration(milliseconds: 420),
      curve: Curves.easeOutQuart,
      builder: (_, value, _) => builder(value),
    );
    final side = switch (widget.part) { Part.both => 0.0, Part.left => 1.0, Part.right => -1.0 };
    return RepaintBoundary(
      child: ClipRect(
        child: eased(
          side,
          (side) => eased(
            widget.asleep ? 0.45 : 1,
            (open) => CustomPaint(painter: _GrillePainter(_wave, side, open, widget.upright), size: Size.infinite),
          ),
        ),
      ),
    );
  }
}

/// The last moments of loudness. The middle of the grille shows now, the edge shows a bit ago.
class _Wave extends ChangeNotifier {
  static const length = 14;
  final _values = List<double>.filled(length, 0);

  void add(double value) {
    _values.setRange(1, length, _values.sublist(0, length - 1));
    _values[0] = value;
    notifyListeners();
  }

  bool get isFlat => _values.every((v) => v < 0.001);

  /// [distance] runs from 0 in the middle to 1 at the edge.
  double at(double distance) {
    final position = distance * (length - 1);
    final index = position.floor().clamp(0, length - 2);
    return _values[index] + (_values[index + 1] - _values[index]) * (position - index);
  }
}

class _GrillePainter extends CustomPainter {
  _GrillePainter(this.wave, this.side, this.open, this.upright) : super(repaint: wave);

  static const _ringsOut = 13;
  final _Wave wave;

  /// 0 shows the whole grille. 1 is the left phone: the middle sits on its right edge. -1 is the right phone.
  final double side;

  /// How far the holes open at rest, from 0 to 1.
  final double open;
  final bool upright;

  @override
  void paint(Canvas canvas, Size size) {
    final whole = upright ? size.width * 0.58 : size.shortestSide / 2;
    final half = min(size.width * 0.9, size.height * 0.72);
    final radius = whole + (half - whole) * side.abs();
    final low = size.height - radius * 0.96; // the lower edge shows completely
    final middle = upright ? min(low, size.height / 2) : size.height / 2;
    final spacing = radius / (_ringsOut + 0.5);
    final rowHeight = spacing * sqrt(3) / 2;
    final paint = Paint()..color = Shade.hole;
    final rows = (radius / rowHeight).floor();

    canvas.translate(size.width / 2 * (1 + side), middle);
    for (var row = -rows; row <= rows; row++) {
      final y = row * rowHeight;
      final shift = row.isOdd ? spacing / 2 : 0.0;
      for (var column = -_ringsOut - 1; column <= _ringsOut; column++) {
        final x = column * spacing + shift;
        final distance = sqrt(x * x + y * y) / radius;
        if (distance > 1 - 0.4 / _ringsOut) continue;
        // Holes shrink towards the edge, and open up to almost touching at full volume.
        final rest = (0.33 - 0.13 * distance) * open;
        final hole = rest + (0.47 - rest) * wave.at(distance);
        canvas.drawCircle(Offset(x, y), hole * spacing, paint);
      }
    }
  }

  @override
  bool shouldRepaint(_GrillePainter old) => old.wave != wave || old.side != side || old.open != open || old.upright != upright;
}
