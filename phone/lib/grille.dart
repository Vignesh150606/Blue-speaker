import 'dart:math';

import 'package:flutter/scheduler.dart';
import 'package:material_ui/material_ui.dart';

import 'style.dart';

/// A round speaker grille. Its holes open with the sound, and the sound spreads outwards
/// from the middle.
class Grille extends StatefulWidget {
  const Grille({super.key, this.level, this.searching = false});

  /// Loudness now, from 0 to 1. Null means the grille is at rest.
  final ValueGetter<double>? level;

  /// Sends a slow ripple outwards while looking for the laptop.
  final bool searching;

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
  Widget build(BuildContext context) => RepaintBoundary(
    child: AspectRatio(aspectRatio: 1, child: CustomPaint(painter: _GrillePainter(_wave))),
  );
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
  _GrillePainter(this.wave) : super(repaint: wave);

  static const _ringsOut = 13;
  final _Wave wave;

  @override
  void paint(Canvas canvas, Size size) {
    final radius = size.shortestSide / 2;
    final spacing = radius / (_ringsOut + 0.5);
    final rowHeight = spacing * sqrt(3) / 2;
    final paint = Paint()..color = Shade.hole;
    final rows = (radius / rowHeight).floor();

    canvas.translate(size.width / 2, size.height / 2);
    for (var row = -rows; row <= rows; row++) {
      final y = row * rowHeight;
      final shift = row.isOdd ? spacing / 2 : 0.0;
      for (var column = -_ringsOut - 1; column <= _ringsOut; column++) {
        final x = column * spacing + shift;
        final distance = sqrt(x * x + y * y) / radius;
        if (distance > 1 - 0.4 / _ringsOut) continue;
        // Holes shrink towards the edge, and open up to almost touching at full volume.
        final rest = 0.33 - 0.13 * distance;
        final hole = rest + (0.47 - rest) * wave.at(distance);
        canvas.drawCircle(Offset(x, y), hole * spacing, paint);
      }
    }
  }

  @override
  bool shouldRepaint(_GrillePainter old) => old.wave != wave;
}
