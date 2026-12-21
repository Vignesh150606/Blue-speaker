import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import 'home.dart';
import 'speaker.dart';
import 'style.dart';

void main() {
  LicenseRegistry.addLicense(() async* {
    yield LicenseEntryWithLineBreaks(['Archivo'], await rootBundle.loadString('assets/fonts/OFL.txt'));
  });
  runApp(BlueSpeakerApp(speaker: Speaker()));
}

class BlueSpeakerApp extends StatelessWidget {
  const BlueSpeakerApp({super.key, required this.speaker});

  final Speaker speaker;

  @override
  Widget build(BuildContext context) => AnnotatedRegion(
    value: SystemUiOverlayStyle.light,
    child: MaterialApp(
      title: 'Blue Speaker',
      debugShowCheckedModeBanner: false,
      theme: appTheme(),
      home: HomeScreen(speaker: speaker),
    ),
  );
}
