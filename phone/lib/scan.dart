import 'package:material_ui/material_ui.dart';
import 'package:mobile_scanner/mobile_scanner.dart';

import 'speaker.dart';
import 'style.dart';

/// The camera. Closes itself once it has read a laptop's code.
class ScanScreen extends StatefulWidget {
  const ScanScreen({super.key, required this.speaker});

  final Speaker speaker;

  @override
  State<ScanScreen> createState() => _ScanScreenState();
}

class _ScanScreenState extends State<ScanScreen> {
  final _camera = MobileScannerController(formats: const [BarcodeFormat.qrCode]);
  bool _busy = false;
  String _hint = 'Point the camera at the code on your laptop.';

  Future<void> _onDetect(BarcodeCapture capture) async {
    final text = capture.barcodes.firstOrNull?.rawValue;
    if (text == null || _busy) return;
    _busy = true;
    final result = await widget.speaker.pair(text);
    if (!mounted) return;
    if (result == PairResult.ok) {
      Navigator.pop(context);
      return;
    }
    setState(() {
      _hint = result == PairResult.newerVersion
          ? 'This laptop has a newer Blue Speaker. Update this app, then scan again.'
          : 'That is a different QR code. Scan the one in Blue Speaker on your laptop.';
    });
    _busy = false;
  }

  @override
  void dispose() {
    _camera.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    body: SafeArea(
      child: Column(
        children: [
          Align(
            alignment: Alignment.centerLeft,
            child: Padding(
              padding: const EdgeInsets.fromLTRB(12, 4, 12, 4),
              child: TextButton(onPressed: () => Navigator.pop(context), child: const Text('Cancel')),
            ),
          ),
          Expanded(
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 24),
              child: ClipRRect(
                borderRadius: BorderRadius.circular(20),
                child: MobileScanner(
                  controller: _camera,
                  onDetect: _onDetect,
                  placeholderBuilder: (_) => const ColoredBox(color: Shade.hole),
                  errorBuilder: (_, error) => _CameraProblem(error: error, onRetry: _camera.start),
                ),
              ),
            ),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(24, 20, 24, 28),
            child: Semantics(liveRegion: true, child: Text(_hint, style: Lettering.strong, textAlign: TextAlign.center)),
          ),
        ],
      ),
    ),
  );
}

class _CameraProblem extends StatelessWidget {
  const _CameraProblem({required this.error, required this.onRetry});

  final MobileScannerException error;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) {
    final denied = error.errorCode == MobileScannerErrorCode.permissionDenied;
    return ColoredBox(
      color: Shade.hole,
      child: Padding(
        padding: const EdgeInsets.all(24),
        child: Column(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            Text(
              denied
                  ? 'Blue Speaker needs the camera to read the code. Allow it in Settings, under Apps, Blue Speaker, Permissions.'
                  : 'The camera did not start. Close other apps that use it, then try again.',
              style: Lettering.body,
              textAlign: TextAlign.center,
            ),
            const SizedBox(height: 16),
            FilledButton(onPressed: onRetry, child: const Text('Try again')),
          ],
        ),
      ),
    );
  }
}
