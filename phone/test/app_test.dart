import 'dart:async';
import 'dart:io';
import 'dart:math';
import 'dart:ui' as ui;

import 'package:blue_speaker/dial.dart';
import 'package:blue_speaker/grille.dart';
import 'package:blue_speaker/main.dart';
import 'package:blue_speaker/seek.dart';
import 'package:blue_speaker/speaker.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class FakeSpeaker implements Speaker {
  FakeSpeaker({this.saved = const [], this.first = const SpeakerState()});

  List<Laptop> saved;
  final SpeakerState first;
  final calls = <String>[];
  final stateEvents = StreamController<SpeakerState>.broadcast();
  final meterEvents = StreamController<Meter>.broadcast();

  @override
  Stream<SpeakerState> get states async* {
    yield first;
    yield* stateEvents.stream;
  }

  @override
  Stream<Meter> get meter => meterEvents.stream;
  @override
  Future<List<Laptop>> laptops() async => saved;
  @override
  Future<Mode> mode() async => Mode.video;
  @override
  Future<PairResult> pair(String code) async => PairResult.ok;
  @override
  Future<void> connect(String id) async => calls.add('connect $id');
  @override
  Future<void> disconnect() async => calls.add('disconnect');
  @override
  Future<void> openNetworkSettings() async => calls.add('network settings');
  @override
  Future<void> press(MediaButton button) async => calls.add('press ${button.name}');
  @override
  Future<void> jump(Duration to) async => calls.add('jump ${to.inSeconds}');
  @override
  Future<void> resume() async => calls.add('resume');
  @override
  Future<bool> connectsItself() async => false;
  @override
  Future<void> setConnectsItself(bool on) async => calls.add('by itself $on');
  Sound current = (volume: 60, bass: 0, treble: 0, canGoLouder: true, earlierMs: 0);
  @override
  Future<Sound> sound() async => current;
  @override
  Future<void> setVolume(int percent) async => calls.add('volume $percent');
  @override
  Future<void> setEarlier(int ms) async => calls.add('earlier $ms');
  @override
  Future<void> setTone({required int bass, required int treble}) async => calls.add('tone $bass $treble');
  @override
  Future<void> setMode(Mode mode) async => calls.add('mode ${mode.name}');
  @override
  Future<void> forget(String id) async {
    calls.add('forget $id');
    saved = saved.where((laptop) => laptop.id != id).toList();
  }
}

const asus = (id: 'a', name: 'My laptop');
const connected = SpeakerState(phase: Phase.connected, laptop: 'My laptop', buttonsWork: true);

/// Turns the ring from one place to another, both from 0 at the quiet end to 1 at the loud end.
Future<void> turn(WidgetTester tester, double from, double to, {Part part = Part.both}) async {
  final box = tester.getRect(find.byType(VolumeDial));
  final shape = DialShape(box.size, part.side, 0);
  final finger = await tester.startGesture(box.topLeft + shape.at(from));
  for (var i = 1; i <= 20; i++) {
    await finger.moveTo(box.topLeft + shape.at(from + (to - from) * i / 20));
    await tester.pump(const Duration(milliseconds: 16));
  }
  await finger.up();
  await tester.pump();
}

/// Set SCREENSHOTS to a folder to save what each test shows.
Future<void> shoot(WidgetTester tester, String name) async {
  final folder = Platform.environment['SCREENSHOTS'];
  if (folder == null) return;
  final boundary = tester.renderObject<RenderRepaintBoundary>(find.byKey(const ValueKey('shot')));
  await tester.runAsync(() async {
    final image = await boundary.toImage(pixelRatio: 2);
    final data = await image.toByteData(format: ui.ImageByteFormat.png);
    File('$folder/$name.png').writeAsBytesSync(data!.buffer.asUint8List());
  });
}

Future<void> show(WidgetTester tester, FakeSpeaker speaker, {Size size = const Size(390, 844), double textScale = 1}) async {
  tester.view.physicalSize = size;
  tester.view.devicePixelRatio = 1;
  tester.platformDispatcher.textScaleFactorTestValue = textScale;
  addTearDown(tester.view.reset);
  addTearDown(tester.platformDispatcher.clearTextScaleFactorTestValue);
  await tester.pumpWidget(
    RepaintBoundary(
      key: const ValueKey('shot'),
      child: BlueSpeakerApp(speaker: speaker),
    ),
  );
  await tester.pump();
  await tester.pump();
}

/// Lets the speaker move for a moment, as it does with music.
Future<void> sound(WidgetTester tester, FakeSpeaker speaker) async {
  for (var i = 0; i < 40; i++) {
    speaker.meterEvents.add((level: 0.16 + 0.15 * sin(i / 2.2), delayMs: 112, interruptions: 0, playing: true));
    await tester.pump(const Duration(milliseconds: 34));
  }
}

void main() {
  setUpAll(() async {
    for (final (family, files) in [
      ('Archivo', ['Archivo-Regular', 'Archivo-SemiBold']),
      ('Archivo Expanded', ['ArchivoExpanded-ExtraBold']),
    ]) {
      final loader = FontLoader(family);
      for (final file in files) {
        loader.addFont(rootBundle.load('assets/fonts/$file.ttf'));
      }
      await loader.load();
    }
    // Only for the screenshots: without it, every icon is drawn as a square.
    final icons = File('${Platform.environment['FLUTTER_ROOT']}/bin/cache/artifacts/material_fonts/MaterialIcons-Regular.otf');
    if (icons.existsSync()) {
      await (FontLoader('MaterialIcons')..addFont(icons.readAsBytes().then((bytes) => ByteData.sublistView(bytes)))).load();
    }
  });

  testWidgets('first start explains what to do', (tester) async {
    await show(tester, FakeSpeaker());
    expect(find.text('Scan code'), findsOneWidget);
    expect(find.textContaining('Get the laptop app at'), findsOneWidget);
    await shoot(tester, 'phone-first');
  });

  testWidgets('a saved laptop connects with one tap', (tester) async {
    final speaker = FakeSpeaker(saved: [asus, (id: 'b', name: 'Lab PC 14')]);
    await show(tester, speaker);
    await shoot(tester, 'phone-choose');
    await tester.tap(find.text('My laptop'));
    expect(speaker.calls, ['connect a']);
  });

  testWidgets('forgetting asks first', (tester) async {
    final speaker = FakeSpeaker(saved: [asus]);
    await show(tester, speaker);
    await tester.tap(find.text('Forget'));
    await tester.pumpAndSettle();
    expect(speaker.calls, isEmpty);
    await tester.tap(find.widgetWithText(TextButton, 'Forget').last);
    await tester.pumpAndSettle();
    expect(speaker.calls, ['forget a']);
    expect(find.text('Scan code'), findsOneWidget);
  });

  testWidgets('playing shows the delay and switches mode', (tester) async {
    final speaker = FakeSpeaker(saved: [asus], first: connected);
    await show(tester, speaker);
    for (var i = 0; i < 40; i++) {
      speaker.meterEvents.add((level: 0.16 + 0.15 * sin(i / 2.2), delayMs: 112, interruptions: 0, playing: true));
      await tester.pump(const Duration(milliseconds: 34));
    }
    expect(find.text('About 112 ms behind the laptop'), findsOneWidget);
    await shoot(tester, 'phone-playing');
    await tester.tap(find.text('Music'));
    await tester.tap(find.text('Disconnect'));
    expect(speaker.calls, ['mode music', 'disconnect']);
  });

  testWidgets('paused by a call offers to resume', (tester) async {
    final speaker = FakeSpeaker(
      first: const SpeakerState(phase: Phase.connected, laptop: 'My laptop', held: true),
    );
    await show(tester, speaker);
    await tester.pump(const Duration(milliseconds: 600));
    await tester.pump(const Duration(milliseconds: 600));
    await tester.tap(find.text('Resume'));
    expect(speaker.calls, ['resume']);
    await shoot(tester, 'phone-held');
  });

  testWidgets('a slow search suggests the hotspot', (tester) async {
    final speaker = FakeSpeaker(
      first: const SpeakerState(phase: Phase.searching, laptop: 'My laptop'),
    );
    await show(tester, speaker);
    expect(find.textContaining('hotspot'), findsNothing);
    await tester.pump(const Duration(seconds: 9));
    expect(find.textContaining('hotspot'), findsOneWidget);
    for (var i = 0; i < 16; i++) {
      await tester.pump(const Duration(milliseconds: 34));
    }
    await shoot(tester, 'phone-searching');
  });

  testWidgets('every clue says what to do, while searching and after', (tester) async {
    for (final clue in Clue.values) {
      for (final state in [
        SpeakerState(phase: Phase.searching, laptop: 'My laptop', clue: clue),
        SpeakerState(phase: Phase.waiting, laptop: 'My laptop', clue: clue),
        SpeakerState(laptop: 'My laptop', problem: Problem.notFound, clue: clue),
      ]) {
        for (final (size, scale) in [(const Size(390, 844), 1.0), (const Size(320, 568), 1.6)]) {
          final speaker = FakeSpeaker(saved: [asus], first: state);
          await show(tester, speaker, size: size, textScale: scale);
          for (var i = 0; i < 16; i++) {
            await tester.pump(const Duration(milliseconds: 34));
          }
          expect(tester.takeException(), isNull, reason: '$clue ${state.phase}');
          final link = find.text('Open network settings');
          expect(link, clue == Clue.appClosed || clue == Clue.blocked ? findsNothing : findsOneWidget);
          if (scale == 1) await shoot(tester, 'clue-${state.phase.name}-${clue.name}');
          await tester.pumpWidget(const SizedBox());
        }
      }
    }
  });

  testWidgets('a room of phones, and turning one half of the speaker', (tester) async {
    final speaker = FakeSpeaker(first: const SpeakerState(phase: Phase.connected, laptop: 'My laptop', buttonsWork: true, together: true));
    await show(tester, speaker);
    await tester.pump(const Duration(milliseconds: 600));
    expect(find.text('Ready to play with your other phones'), findsOneWidget);
    await sound(tester, speaker);
    expect(find.text('Playing in step with your other phones'), findsOneWidget);
    await shoot(tester, 'phone-room');
    for (final part in [Part.left, Part.right]) {
      speaker.stateEvents.add(SpeakerState(phase: Phase.connected, laptop: 'My laptop', buttonsWork: true, together: true, part: part));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 600));
      await tester.pump(const Duration(milliseconds: 600));
      speaker.calls.clear();
      await turn(tester, 0.3, 0.4, part: part); // 20 % louder
      expect(int.parse(speaker.calls.last.split(' ')[1]), inInclusiveRange(79, 81), reason: part.name);
      await tester.pump(const Duration(milliseconds: 500)); // the fake phone says 60 again
    }
  });

  testWidgets('every problem says what happened, even on a small phone with large text', (tester) async {
    for (final problem in Problem.values) {
      await show(
        tester,
        FakeSpeaker(
          saved: [asus],
          first: SpeakerState(laptop: 'My laptop', problem: problem),
        ),
        size: const Size(320, 568),
        textScale: 1.6,
      );
      expect(tester.takeException(), isNull, reason: problem.name);
      if (problem == Problem.notFound) await shoot(tester, 'phone-small-problem');
      await tester.pumpWidget(const SizedBox());
    }
  });

  testWidgets('the buttons control the laptop', (tester) async {
    final speaker = FakeSpeaker(first: connected);
    await show(tester, speaker);
    for (final name in ['Previous', 'Play', 'Next']) {
      await tester.tap(find.byTooltip(name));
    }
    expect(speaker.calls, ['press previous', 'press playPause', 'press next']);
  });

  testWidgets('connecting by itself', (tester) async {
    final speaker = FakeSpeaker(saved: [asus]);
    await show(tester, speaker);
    await shoot(tester, 'phone-off');
    await tester.tap(find.byType(Switch));
    expect(speaker.calls, ['by itself true']);

    speaker.stateEvents.add(const SpeakerState(phase: Phase.waiting, laptop: 'My laptop'));
    await tester.pump();
    await tester.pump(const Duration(seconds: 1));
    await shoot(tester, 'phone-waiting');
    await tester.tap(find.text('Stop waiting'));
    expect(speaker.calls.last, 'disconnect');
  });

  testWidgets('buttons follow the player on the laptop', (tester) async {
    final speaker = FakeSpeaker(
      first: const SpeakerState(phase: Phase.connected, laptop: 'My laptop', buttonsWork: true, hasNext: false),
    );
    await show(tester, speaker);
    IconButton button(IconData icon) => tester.widget<IconButton>(find.widgetWithIcon(IconButton, icon));
    expect(button(Icons.skip_next_rounded).onPressed, isNull);
    expect(button(Icons.skip_previous_rounded).onPressed, isNotNull);
    expect(find.byIcon(Icons.play_arrow_rounded), findsOneWidget);
    speaker.meterEvents.add((level: 0.0, delayMs: 60, interruptions: 0, playing: true)); // a quiet part
    await tester.pump(const Duration(milliseconds: 50));
    await tester.pump(const Duration(milliseconds: 50));
    expect(find.byIcon(Icons.pause_rounded), findsOneWidget);
    await shoot(tester, 'phone-no-next');
  });

  testWidgets('shows the song and its cover', (tester) async {
    final cover = File('test/cover.jpg').readAsBytesSync();
    SpeakerState playing(Song? song, {Part part = Part.both, bool held = false}) =>
        SpeakerState(phase: Phase.connected, laptop: 'My laptop', buttonsWork: true, song: song, part: part, held: held);
    final speaker = FakeSpeaker(first: playing((title: 'Harbour Lights', artist: 'The Paper Boats', cover: null)));
    await show(tester, speaker);
    speaker.meterEvents.add((level: 0.5, delayMs: 81, interruptions: 0, playing: true));
    await tester.pump(const Duration(seconds: 1));
    expect(find.text('Harbour Lights'), findsOneWidget);
    expect(find.text('The Paper Boats'), findsOneWidget);
    expect(find.text('Playing sound from My laptop'), findsOneWidget);
    expect(find.byIcon(Icons.music_note), findsOneWidget);
    await shoot(tester, 'phone-song-no-cover');

    speaker.stateEvents.add(playing((title: 'Harbour Lights', artist: 'The Paper Boats', cover: cover)));
    await tester.pump();
    await tester.runAsync(() => precacheImage(MemoryImage(cover), tester.element(find.text('Harbour Lights'))));
    await tester.pump(const Duration(seconds: 1));
    expect(find.byIcon(Icons.music_note), findsNothing);
    await shoot(tester, 'phone-song');
    speaker.stateEvents.add(playing(null));
    await tester.pump();
    await tester.pump(const Duration(seconds: 1));
    expect(find.text('Playing sound from'), findsOneWidget);
    expect(find.text('My laptop'), findsOneWidget);
  });

  testWidgets('the seek bar follows the song and jumps on letting go', (tester) async {
    final cover = File('test/cover.jpg').readAsBytesSync();
    SpeakerState at(int seconds, {String title = 'Harbour Lights', double speed = 0, bool canSeek = true, int length = 208}) => SpeakerState(
      phase: Phase.connected,
      laptop: 'My laptop',
      buttonsWork: true,
      song: (title: title, artist: 'The Paper Boats', cover: cover),
      timeline: Timeline(position: Duration(seconds: seconds), duration: Duration(seconds: length), speed: speed, canSeek: canSeek),
    );
    final speaker = FakeSpeaker(first: at(83));
    await show(tester, speaker);
    await tester.runAsync(() => precacheImage(MemoryImage(cover), tester.element(find.text('Harbour Lights'))));
    speaker.meterEvents.add((level: 0.5, delayMs: 81, interruptions: 0, playing: true));
    await tester.pump(const Duration(seconds: 1));
    expect(find.text('1:23'), findsOneWidget);
    expect(find.text('3:28'), findsOneWidget);
    await sound(tester, speaker);
    await shoot(tester, 'phone-seek');

    final bar = find.descendant(of: find.byType(SeekBar), matching: find.byType(Slider));
    final drag = await tester.startGesture(tester.getCenter(bar));
    await drag.moveBy(const Offset(40, 0));
    await tester.pump();
    expect(speaker.calls, isEmpty); // only on letting go
    speaker.stateEvents.add(at(84));
    await tester.pump();
    await tester.pump();
    expect(find.text('1:24'), findsNothing); // the finger holds it
    await drag.up();
    await tester.pump();
    expect(speaker.calls, hasLength(1));
    final to = int.parse(speaker.calls.single.replaceFirst('jump ', ''));
    expect(to, inInclusiveRange(105, 160));
    expect(find.text(clockTime(Duration(seconds: to))), findsOneWidget); // and does not snap back

    // Another song starts under the finger: letting go must not move that one.
    speaker.calls.clear();
    final late = await tester.startGesture(tester.getCenter(bar));
    await late.moveBy(const Offset(40, 0));
    speaker.stateEvents.add(at(0, title: 'Low Tide', length: 4000));
    await tester.pump();
    await tester.pump();
    await late.moveBy(const Offset(10, 0));
    await late.up();
    await tester.pump(const Duration(seconds: 1));
    expect(speaker.calls, isEmpty);
    expect(find.text('0:00'), findsOneWidget);
    expect(find.text('1:06:40'), findsOneWidget);

    speaker.stateEvents.add(at(10, speed: 1, canSeek: false));
    await tester.pump();
    await tester.pump();
    await tester.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 1100)));
    await tester.pump(const Duration(milliseconds: 250));
    expect(find.text('0:11'), findsOneWidget);
    expect(tester.widget<Slider>(bar).onChanged, isNull);
    await shoot(tester, 'phone-seek-fixed');
    await tester.pumpWidget(const SizedBox());
  });

  testWidgets('a long song title fits everywhere', (tester) async {
    const song = (
      title: 'வெண்மதி வெண்மதியே நில்லு, the very long official lyric video in high quality',
      artist: 'A long list of singers, composers and writers',
      cover: null,
    );
    for (final (i, size) in const [Size(320, 568), Size(390, 844), Size(844, 390)].indexed) {
      for (final part in Part.values) {
        await show(
          tester,
          FakeSpeaker(
            first: SpeakerState(
              phase: Phase.connected,
              laptop: 'DESKTOP-A1B2C3D4E5',
              buttonsWork: true,
              song: song,
              part: part,
              timeline: Timeline(position: const Duration(minutes: 70), duration: const Duration(hours: 11), speed: 0),
            ),
          ),
          size: size,
          textScale: i == 0 ? 1.6 : 1,
        );
        await tester.pump(const Duration(seconds: 1));
        expect(tester.takeException(), isNull);
        if (part == Part.left) await shoot(tester, 'phone-song-long-$i');
        await tester.pumpWidget(const SizedBox());
      }
    }
  });

  testWidgets('two phones', (tester) async {
    final speaker = FakeSpeaker(
      first: const SpeakerState(phase: Phase.connected, laptop: 'My laptop', buttonsWork: true, part: Part.left, together: true),
    );
    await show(tester, speaker);
    expect(find.text('Ready for the left side from'), findsOneWidget);
    for (var i = 0; i < 40; i++) {
      speaker.meterEvents.add((level: 0.16 + 0.15 * sin(i / 2.2), delayMs: 140, interruptions: 0, playing: true));
      await tester.pump(const Duration(milliseconds: 34));
    }
    expect(find.text('Playing the left side from'), findsOneWidget);
    await shoot(tester, 'phone-left');
    speaker.stateEvents.add(const SpeakerState(phase: Phase.connected, laptop: 'My laptop', buttonsWork: true, part: Part.right, together: true));
    for (var i = 0; i < 40; i++) {
      speaker.meterEvents.add((level: 0.16 + 0.15 * sin(i / 2.2), delayMs: 140, interruptions: 0, playing: true));
      await tester.pump(const Duration(milliseconds: 34));
    }
    await shoot(tester, 'phone-right');
    await tester.tap(find.text('Sound'));
    for (var i = 0; i < 12; i++) {
      await tester.pump(const Duration(milliseconds: 50));
    }
    await tester.drag(find.byType(Slider).last, const Offset(60, 0));
    expect(speaker.calls.last, startsWith('earlier '));
    await tester.pump();
    await shoot(tester, 'phone-timing');
  });

  testWidgets('sound settings', (tester) async {
    final speaker = FakeSpeaker(first: connected);
    await show(tester, speaker);
    Future<void> settle() async {
      for (var i = 0; i < 12; i++) {
        await tester.pump(const Duration(milliseconds: 50));
      }
    }

    await settle();
    expect(find.text('60 %'), findsOneWidget);
    // Only touching it changes nothing, wherever the finger lands.
    await turn(tester, 0.95, 0.95);
    expect(speaker.calls, isEmpty);
    // 60 % is at 0.3 of the ring. A quarter of the ring is 50 %.
    await turn(tester, 0.3, 0.55);
    expect(speaker.calls.last, 'volume 110');
    // It stops at both ends instead of going around.
    await turn(tester, 0.55, 0.0);
    await turn(tester, 0.5, 0.1);
    expect(speaker.calls.last, 'volume 0');
    speaker.current = (volume: 95, bass: 0, treble: 0, canGoLouder: true, earlierMs: 0);
    await settle();
    await tester.tap(find.byTooltip('Louder'));
    expect(speaker.calls.last, 'volume 100');

    speaker.current = (volume: 140, bass: 5, treble: -2, canGoLouder: true, earlierMs: 0);
    await settle();
    expect(find.text('140 %'), findsOneWidget);
    await shoot(tester, 'phone-loud');

    // Headphones are plugged in.
    speaker.current = (volume: 100, bass: 5, treble: -2, canGoLouder: false, earlierMs: 0);
    await settle();
    expect(tester.widget<IconButton>(find.widgetWithIcon(IconButton, Icons.add_rounded)).onPressed, isNull);
    await shoot(tester, 'phone-headphones');

    await tester.tap(find.text('Sound'));
    await settle();
    expect(find.text('+5'), findsOneWidget);
    await tester.drag(find.byType(Slider).first, const Offset(80, 0));
    expect(speaker.calls.last, startsWith('tone '));
    await shoot(tester, 'phone-sound');

    // The connection ends while the settings are open.
    speaker.stateEvents.add(const SpeakerState(laptop: 'My laptop', problem: Problem.laptopQuit));
    await settle();
    expect(find.text('Reset bass and treble'), findsNothing);
  });

  testWidgets('an older laptop app gets no buttons', (tester) async {
    await show(
      tester,
      FakeSpeaker(
        first: const SpeakerState(phase: Phase.connected, laptop: 'My laptop'),
      ),
    );
    expect(find.byTooltip('Next'), findsNothing);
  });

  testWidgets('playing fits a small phone with large text', (tester) async {
    const state = SpeakerState(phase: Phase.connected, laptop: 'My laptop', buttonsWork: true, part: Part.right);
    await show(tester, FakeSpeaker(first: state), size: const Size(320, 568), textScale: 1.6);
    await tester.pump(const Duration(milliseconds: 500));
    expect(tester.takeException(), isNull);
    await shoot(tester, 'phone-small-playing');
  });

  testWidgets('sideways fits', (tester) async {
    await show(
      tester,
      FakeSpeaker(saved: [asus], first: connected),
      size: const Size(780, 360),
    );
    await tester.pump(const Duration(milliseconds: 600));
    await tester.pump(const Duration(milliseconds: 600));
    expect(tester.takeException(), isNull);
    await shoot(tester, 'phone-sideways');
  });

  test('a song from Kotlin keeps its picture between events', () async {
    TestWidgetsFlutterBinding.ensureInitialized();
    final messenger = TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
    messenger.setMockStreamHandler(
      const EventChannel('bluespeaker/state'),
      MockStreamHandler.inline(
        onListen: (_, events) {
          for (final (id, bytes) in [(0, null), (7, [1, 2]), (7, [1, 2]), (8, [3])]) {
            events.success({
              'phase': 'CONNECTED', 'laptop': 'X', 'held': false, 'problem': null, 'buttonsWork': true, 'hasNext': true, 'hasPrevious': true, 'part': 'BOTH', 'together': true, 'clue': 'NOT_HERE',
              'song': {'title': 'T', 'artist': 'A', 'cover': bytes == null ? null : Uint8List.fromList(bytes), 'coverId': id},
              'timeline': id == 0 ? null : {'position': 5000, 'duration': 9000, 'speed': 0.0, 'canSeek': true},
            });
          }
          events.endOfStream();
        },
      ),
    );
    final states = await Speaker().states.toList();
    final songs = [for (final state in states) state.song!];
    expect(states.first.timeline, isNull);
    expect((states.last.timeline!.now.inSeconds, states.last.timeline!.duration.inSeconds), (5, 9));
    expect(songs.map((song) => song.cover), [null, [1, 2], [1, 2], [3]]);
    expect(identical(songs[1].cover, songs[2].cover), isTrue);
    expect((songs[0].title, songs[0].artist), ('T', 'A'));
  });

  test('names from Kotlin are understood', () async {
    TestWidgetsFlutterBinding.ensureInitialized();
    final messenger = TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
    messenger.setMockStreamHandler(
      const EventChannel('bluespeaker/state'),
      MockStreamHandler.inline(
        onListen: (_, events) {
          for (final name in [
            'LAPTOP_QUIT',
            'LAPTOP_DISCONNECTED',
            'ANOTHER_PHONE',
            'REMOVED',
            'UNKNOWN_KEY',
            'LAPTOP_IS_NEWER',
            'LAPTOP_IS_OLDER',
            'NOT_FOUND',
          ]) {
            events.success({
              'phase': 'OFF',
              'laptop': 'X',
              'held': false,
              'problem': name,
              'buttonsWork': false,
              'hasNext': true,
              'hasPrevious': true,
              'part': 'BOTH', 'together': true, 'clue': 'NOT_HERE',
            });
          }
          events.endOfStream();
        },
      ),
    );
    expect((await Speaker().states.toList()).map((state) => state.problem), Problem.values);
  });
}
