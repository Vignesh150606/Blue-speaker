import 'dart:async';
import 'dart:math';

import 'package:flutter/gestures.dart';
import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import 'grille.dart';
import 'speaker.dart';
import 'style.dart';

/// The ring of holes around the grille. Turning it sets the volume, as on a real speaker.
///
/// It follows how far a finger turns, never where it lands, so that a touch by accident
/// cannot make the sound jump.
class VolumeDial extends StatefulWidget {
  const VolumeDial({super.key, required this.speaker, required this.part, required this.top});

  final Speaker speaker;
  final Part part;

  /// Space to keep free above, for the status bar.
  final double top;

  @override
  State<VolumeDial> createState() => _VolumeDialState();
}

class _VolumeDialState extends State<VolumeDial> {
  static const _step = 5;

  late final Timer _refresh;
  int? _percent;
  bool _canGoLouder = true;
  bool _moving = false;

  /// Where the finger was, and the volume it has turned to so far. Finer than what is set.
  double _angle = 0, _turned = 0;

  int get _most => _canGoLouder ? 200 : 100;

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

  void _set(int percent) {
    final before = _percent;
    if (before == null) return;
    final now = percent.clamp(0, _most);
    if (now == before) return;
    if (now == 100) {
      HapticFeedback.mediumImpact();
    } else if (now ~/ _step != before ~/ _step) {
      HapticFeedback.selectionClick(); // the clicks of a real knob
    }
    setState(() => _percent = now);
    widget.speaker.setVolume(now);
  }

  void _begin(Offset from) {
    _moving = true;
    _angle = from.direction;
    _turned = (_percent ?? 0).toDouble();
  }

  void _turn(Offset to, DialShape shape) {
    var by = to.direction - _angle;
    if (by > pi) by -= 2 * pi;
    if (by < -pi) by += 2 * pi;
    _angle = to.direction;
    // Stops at both ends, so it cannot go around from silent to loudest.
    _turned = (_turned + by / shape.sweep * _most).clamp(0, _most).toDouble();
    _set((_turned - 100).abs() < 5 ? 100 : _turned.round()); // easy to stop exactly at 100
  }

  @override
  Widget build(BuildContext context) {
    final percent = _percent;
    final still = MediaQuery.disableAnimationsOf(context);
    return LayoutBuilder(
      builder: (context, box) => TweenAnimationBuilder(
        tween: Tween<double>(end: widget.part.side),
        duration: still ? Duration.zero : const Duration(milliseconds: 420),
        curve: Curves.easeOutQuart,
        builder: (context, side, _) {
          final shape = DialShape(box.biggest, side, widget.top);
          return Stack(
            children: [
              Positioned.fill(
                child: Semantics(
                  slider: true,
                  label: 'Volume',
                  value: '${percent ?? 0} %',
                  increasedValue: '${min((percent ?? 0) + _step, _most)} %',
                  decreasedValue: '${max((percent ?? 0) - _step, 0)} %',
                  onIncrease: percent == null ? null : () => _set(percent + _step),
                  onDecrease: percent == null ? null : () => _set(percent - _step),
                  child: RawGestureDetector(
                    behavior: HitTestBehavior.translucent,
                    gestures: {
                      _RingRecognizer: GestureRecognizerFactoryWithHandlers<_RingRecognizer>(_RingRecognizer.new, (ring) {
                        ring
                          ..holds = shape.holds
                          ..onStart = ((touch) => _begin(touch.localPosition - shape.centre))
                          ..onUpdate = ((touch) => _turn(touch.localPosition - shape.centre, shape))
                          ..onEnd = ((_) => _moving = false)
                          ..onCancel = (() => _moving = false);
                      }),
                    },
                    child: TweenAnimationBuilder(
                      tween: Tween<double>(end: (percent ?? 0).toDouble()),
                      duration: still || _moving ? Duration.zero : const Duration(milliseconds: 220),
                      curve: Curves.easeOutCubic,
                      builder: (_, shown, _) => CustomPaint(
                        painter: _RingPainter(shape, shown, _canGoLouder, known: percent != null),
                        size: Size.infinite,
                      ),
                    ),
                  ),
                ),
              ),
              Positioned.fromRect(
                rect: shape.readout,
                child: Flex(
                  direction: shape.beside ? Axis.vertical : Axis.horizontal,
                  verticalDirection: VerticalDirection.up, // louder is above
                  mainAxisAlignment: MainAxisAlignment.center,
                  children: [
                    _nudge(Icons.remove_rounded, 'Quieter', percent == null || percent == 0 ? null : () => _set(percent - _step)),
                    ExcludeSemantics(
                      child: SizedBox(
                        width: shape.beside ? 124 : 92,
                        child: Text(
                          percent == null ? '' : '$percent %',
                          textAlign: TextAlign.center,
                          maxLines: 1,
                          softWrap: false,
                          textScaler: MediaQuery.textScalerOf(context).clamp(maxScaleFactor: 1.15),
                          style: Lettering.title.copyWith(fontSize: shape.beside ? 28 : 21, height: 1.6, fontFeatures: const [FontFeature.tabularFigures()]),
                        ),
                      ),
                    ),
                    _nudge(Icons.add_rounded, 'Louder', percent == null || percent >= _most ? null : () => _set(percent + _step)),
                  ],
                ),
              ),
            ],
          );
        },
      ),
    );
  }

  Widget _nudge(IconData icon, String name, VoidCallback? onPressed) => IconButton(
    onPressed: onPressed,
    tooltip: name,
    icon: Icon(icon, size: 26),
    color: Shade.paper,
    disabledColor: Shade.paper.withValues(alpha: 0.35),
    constraints: const BoxConstraints.tightFor(width: 48, height: 48),
  );
}

/// Takes a finger that lands on the ring at once, so that the page does not scroll with it.
/// Everywhere else the page scrolls as usual.
class _RingRecognizer extends PanGestureRecognizer {
  _RingRecognizer() {
    dragStartBehavior = DragStartBehavior.down;
  }

  bool Function(Offset)? holds;

  @override
  bool isPointerAllowed(PointerEvent event) => (holds?.call(event.localPosition) ?? false) && super.isPointerAllowed(event);

  @override
  void addAllowedPointer(PointerDownEvent event) {
    super.addAllowedPointer(event);
    resolve(GestureDisposition.accepted);
  }
}

class _RingPainter extends CustomPainter {
  _RingPainter(this.shape, this.percent, this.louder, {required this.known});

  final DialShape shape;
  final double percent;

  /// Whether the ring goes on to 200 %.
  final bool louder;
  final bool known;

  @override
  void paint(Canvas canvas, Size size) {
    final most = louder ? 200 : 100;
    // An even number, so that one hole sits exactly at 100.
    final steps = max(12, (shape.radius * shape.sweep.abs() / 13 / 2).round() * 2);
    final on = Paint()..color = Shade.paper;
    final off = Paint()..color = Shade.hole;
    for (var i = 0; i <= steps; i++) {
      final at = i / steps;
      final past = louder ? max(0.0, at * 2 - 1) : 0.0; // louder than Android itself goes
      canvas.drawCircle(shape.at(at), 2.6 + 2.8 * past, known && at * most <= percent ? on : off);
    }
    if (louder) {
      final way = Offset.fromDirection(shape.angle(0.5));
      canvas.drawLine(
        shape.centre + way * (shape.radius - 7),
        shape.centre + way * (shape.radius + 7),
        (percent >= 100 ? on : off)
          ..strokeWidth = 4
          ..strokeCap = StrokeCap.round,
      );
    }
    if (!known) return;
    final knob = shape.at((percent / most).clamp(0, 1).toDouble());
    canvas.drawCircle(knob + const Offset(0, 3), 14, Paint()..color = Shade.hole.withValues(alpha: 0.45)..maskFilter = const MaskFilter.blur(BlurStyle.normal, 5));
    canvas.drawCircle(knob, 14, on);
    canvas.drawCircle(knob, 4, Paint()..color = Shade.grille);
  }

  @override
  bool shouldRepaint(_RingPainter old) =>
      old.percent != percent || old.louder != louder || old.known != known || !old.shape.sameAs(shape);
}
