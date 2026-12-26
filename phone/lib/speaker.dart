import 'package:flutter/services.dart';

enum Phase { off, searching, reconnecting, connected, waiting }

enum Mode { video, music }

enum Problem { laptopQuit, laptopDisconnected, anotherPhone, removed, unknownKey, laptopIsNewer, laptopIsOlder, notFound }

/// Why the laptop is most likely not found.
enum Clue { noNetwork, otherNetwork, appClosed, notHere, blocked }

enum PairResult { ok, notOurs, newerVersion }

typedef Laptop = ({String id, String name});

/// What this phone plays: everything, or one side while two phones play together.
enum Part {
  both(0),
  left(1),
  right(-1);

  const Part(this.side);

  /// Which way the middle of the speaker lies: 1 is the right edge of the phone, -1 the left one.
  final double side;
}

/// Buttons that control what the laptop plays.
enum MediaButton { playPause, next, previous }

/// Volume in percent, where above 100 is extra loudness that only the phone's own speaker
/// gets, bass and treble in decibels, and how much earlier to play next to a second phone.
typedef Sound = ({int volume, int bass, int treble, bool canGoLouder, int earlierMs});

/// What the laptop plays, as its player names it. The cover is a JPEG, and may come a moment later.
typedef Song = ({String title, String artist, Uint8List? cover});

/// Where the song is. Counts on by itself, because the laptop only tells about changes.
class Timeline {
  Timeline({required this.position, required this.duration, this.speed = 1, this.canSeek = true});

  static final _clock = Stopwatch()..start();

  /// Where it was when this was made. See [now].
  final Duration position;
  final Duration _at = _clock.elapsed;
  final Duration duration;

  /// 0 while it is paused.
  final double speed;
  final bool canSeek;

  Duration get now {
    final time = position + (_clock.elapsed - _at) * speed;
    return time > duration ? duration : time;
  }

  Timeline from(Duration position) => Timeline(position: position, duration: duration, speed: speed, canSeek: canSeek);
}

/// Loudness from 0 to 1, delay behind the laptop, how often the sound has stopped, and
/// whether the laptop has made any sound just now.
typedef Meter = ({double level, int delayMs, int interruptions, bool playing});

class SpeakerState {
  const SpeakerState({
    this.phase = Phase.off,
    this.laptop = '',
    this.held = false,
    this.problem,
    this.buttonsWork = false,
    this.part = Part.both,
    this.together = false,
    this.clue,
    this.hasNext = true,
    this.hasPrevious = true,
    this.song,
    this.timeline,
  });

  final Phase phase;
  final String laptop;

  /// Quiet because of a call, another app or unplugged headphones.
  final bool held;
  final Problem? problem;

  /// Whether the laptop follows [MediaButton]s. Older laptop apps do not.
  final bool buttonsWork;

  /// Whether the laptop's player has something to skip to. True if the laptop cannot tell.
  final bool hasNext, hasPrevious;
  final Part part;

  /// Whether other phones play at the same time.
  final bool together;

  /// Null if there is no telling. Only while the laptop is not found.
  final Clue? clue;

  /// Null if nothing plays, or the laptop cannot tell.
  final Song? song;

  /// Null if the player does not say where it is, as with a live stream.
  final Timeline? timeline;
}

/// Talks to the Kotlin side, which does all the real work.
class Speaker {
  static const _calls = MethodChannel('bluespeaker');
  static const _states = EventChannel('bluespeaker/state');
  static const _meter = EventChannel('bluespeaker/meter');

  Stream<SpeakerState> get states => _states.receiveBroadcastStream().map((event) {
    final map = event as Map;
    return SpeakerState(
      phase: _parse(Phase.values, map['phase'] as String)!,
      laptop: map['laptop'] as String,
      held: map['held'] as bool,
      problem: _parse(Problem.values, map['problem'] as String?),
      buttonsWork: map['buttonsWork'] as bool,
      hasNext: map['hasNext'] as bool,
      hasPrevious: map['hasPrevious'] as bool,
      part: _parse(Part.values, map['part'] as String)!,
      together: map['together'] as bool,
      clue: _parse(Clue.values, map['clue'] as String?),
      song: _song(map['song'] as Map?),
      timeline: switch (map['timeline']) {
        final Map line => Timeline(
          position: Duration(milliseconds: line['position'] as int),
          duration: Duration(milliseconds: line['duration'] as int),
          speed: line['speed'] as double,
          canSeek: line['canSeek'] as bool,
        ),
        _ => null,
      },
    );
  });

  int _coverId = 0;
  Uint8List? _cover;

  Song? _song(Map? map) {
    if (map == null) return null;
    // Every event brings a new copy. Keeping the old one saves drawing the same picture again.
    if (map['coverId'] != _coverId) {
      _coverId = map['coverId'] as int;
      _cover = map['cover'] as Uint8List?;
    }
    return (title: map['title'] as String, artist: map['artist'] as String, cover: _cover);
  }

  Stream<Meter> get meter => _meter.receiveBroadcastStream().map((event) {
    final list = event as List;
    return (level: list[0] as double, delayMs: list[1] as int, interruptions: list[2] as int, playing: list[3] as bool);
  });

  Future<List<Laptop>> laptops() async {
    final list = await _calls.invokeListMethod<Map<Object?, Object?>>('laptops');
    return [for (final item in list!) (id: item['id'] as String, name: item['name'] as String)];
  }

  Future<PairResult> pair(String code) async => _parse(PairResult.values, await _calls.invokeMethod<String>('pair', code))!;

  Future<void> connect(String id) => _calls.invokeMethod('connect', id);
  /// Android's own page with Wi-Fi and the hotspot.
  Future<void> openNetworkSettings() => _calls.invokeMethod('networkSettings');
  Future<void> disconnect() => _calls.invokeMethod('disconnect');
  Future<void> press(MediaButton button) => _calls.invokeMethod('press', _kotlinName(button));
  Future<void> jump(Duration to) => _calls.invokeMethod('jump', to.inMilliseconds);
  Future<void> resume() => _calls.invokeMethod('resume');
  Future<void> forget(String id) => _calls.invokeMethod('forget', id);
  Future<Mode> mode() async => _parse(Mode.values, await _calls.invokeMethod<String>('mode'))!;
  Future<void> setMode(Mode mode) => _calls.invokeMethod('setMode', mode.name.toUpperCase());

  Future<Sound> sound() async {
    final list = (await _calls.invokeListMethod<Object?>('sound'))!;
    return (volume: list[0] as int, bass: list[1] as int, treble: list[2] as int, canGoLouder: list[3] as bool, earlierMs: list[4] as int);
  }

  Future<void> setVolume(int percent) => _calls.invokeMethod('setVolume', percent);
  Future<void> setTone({required int bass, required int treble}) => _calls.invokeMethod('setTone', [bass, treble]);

  Future<void> setEarlier(int ms) => _calls.invokeMethod('setEarlier', ms);
  Future<bool> connectsItself() async => (await _calls.invokeMethod<bool>('connectsItself'))!;
  Future<void> setConnectsItself(bool on) => _calls.invokeMethod('setConnectsItself', on);

  static String _kotlinName(Enum value) => value.name.replaceAllMapped(RegExp('[A-Z]'), (match) => '_${match[0]}').toUpperCase();

  /// Kotlin writes LAPTOP_QUIT where Dart writes laptopQuit.
  static T? _parse<T extends Enum>(List<T> values, String? name) {
    if (name == null) return null;
    final plain = name.replaceAll('_', '').toLowerCase();
    return values.firstWhere((value) => value.name.toLowerCase() == plain);
  }
}
