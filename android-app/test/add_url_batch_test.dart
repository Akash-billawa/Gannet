import 'dart:async';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/app.dart';
import 'package:readm/src/core/download_engine.dart';
import 'package:readm/src/core/download_models.dart';
import 'package:readm/src/data/download_manager.dart';
import 'package:readm/src/data/download_store.dart';
import 'package:readm/src/ui/add_url_sheet.dart';
import 'package:readm/src/ui/theme/gannet_components.dart';
import 'package:readm/src/ui/theme/gannet_theme.dart';

class _FakeDownloadStore implements DownloadStore {
  _FakeDownloadStore(this.tempDir);

  final Directory tempDir;

  @override
  Future<Directory> temporaryDirectory() async => tempDir;

  @override
  Future<SavedFile> saveToDownloads({
    required File file,
    required String fileName,
    String? mimeType,
  }) async {
    return SavedFile(
      path: 'Download/Gannet/$fileName',
      uri: 'content://media/test/$fileName',
    );
  }

  @override
  Future<void> openFile({required String uri, String? mimeType}) async {}

  @override
  Future<void> shareFile({required String uri, String? mimeType}) async {}

  @override
  Future<void> shareText(String text) async {}

  @override
  Future<bool> fileExists(String uri) async => true;
}

class _RunnerCall {
  _RunnerCall({
    required this.uri,
    required this.allocateName,
  });

  final Uri uri;
  final FileNameAllocator allocateName;
  final Completer<DownloadResult> completer = Completer<DownloadResult>();
}

void main() {
  group('AddUrlSheet batch entry', () {
    testWidgets(
      'single-line input keeps Download button label and exact error text',
      (WidgetTester tester) async {
        List<Uri>? submitted;

        await tester.pumpWidget(
          MaterialApp(
            theme: GannetTheme.light(),
            home: Scaffold(
              body: Builder(
                builder: (BuildContext context) => ElevatedButton(
                  key: const Key('open-sheet'),
                  onPressed: () async {
                    submitted = await showAddUrlSheet(context);
                  },
                  child: const Text('Open'),
                ),
              ),
            ),
          ),
        );

        await tester.tap(find.byKey(const Key('open-sheet')));
        await tester.pumpAndSettle();

        final buttonFinder = find.byKey(const Key('download-button'));
        expect(tester.widget<GPrimaryButton>(buttonFinder).label, 'Download');
        expect(tester.widget<GPrimaryButton>(buttonFinder).onPressed, isNull);

        await tester.enterText(
          find.byKey(const Key('url-field')),
          'ftp://bad.example.com/file.zip',
        );
        await tester.pump();

        expect(find.text('Enter a valid http(s) link'), findsOneWidget);
        expect(tester.widget<GPrimaryButton>(buttonFinder).label, 'Download');
        expect(tester.widget<GPrimaryButton>(buttonFinder).onPressed, isNull);

        await tester.enterText(
          find.byKey(const Key('url-field')),
          'https://example.com/single.zip',
        );
        await tester.pump();

        expect(find.byKey(const Key('add-url-preview')), findsOneWidget);
        expect(find.text('single.zip'), findsOneWidget);
        expect(tester.widget<GPrimaryButton>(buttonFinder).label, 'Download');
        expect(
          tester.widget<GPrimaryButton>(buttonFinder).onPressed,
          isNotNull,
        );

        await tester.tap(buttonFinder);
        await tester.pumpAndSettle();

        expect(submitted, hasLength(1));
        expect(submitted!.single.toString(), 'https://example.com/single.zip');
      },
    );

    testWidgets(
      'multi-line valid input ignores blank lines, shows summary, and returns all URIs',
      (WidgetTester tester) async {
        List<Uri>? submitted;

        await tester.pumpWidget(
          MaterialApp(
            theme: GannetTheme.light(),
            home: Scaffold(
              body: Builder(
                builder: (BuildContext context) => ElevatedButton(
                  key: const Key('open-sheet'),
                  onPressed: () async {
                    submitted = await showAddUrlSheet(context);
                  },
                  child: const Text('Open'),
                ),
              ),
            ),
          ),
        );

        await tester.tap(find.byKey(const Key('open-sheet')));
        await tester.pumpAndSettle();

        await tester.enterText(
          find.byKey(const Key('url-field')),
          '  https://example.com/one.zip  \n\n  https%3A%2F%2Fexample.com%2Ftwo.pdf \n   \nhttp://example.org/three.mp3#frag\n',
        );
        await tester.pump();

        expect(find.byKey(const Key('add-url-preview')), findsOneWidget);
        expect(find.text('3 links ready'), findsOneWidget);

        final buttonFinder = find.byKey(const Key('download-button'));
        expect(
          tester.widget<GPrimaryButton>(buttonFinder).label,
          'Download 3 files',
        );
        expect(
          tester.widget<GPrimaryButton>(buttonFinder).onPressed,
          isNotNull,
        );

        await tester.tap(buttonFinder);
        await tester.pumpAndSettle();

        expect(
          submitted?.map((uri) => uri.toString()).toList(),
          <String>[
            'https://example.com/one.zip',
            'https://example.com/two.pdf',
            'http://example.org/three.mp3',
          ],
        );
      },
    );

    testWidgets(
      'multi-line input with any invalid line shows error and disables submit',
      (WidgetTester tester) async {
        List<Uri>? submitted = <Uri>[Uri.parse('https://sentinel.example/')];

        await tester.pumpWidget(
          MaterialApp(
            theme: GannetTheme.light(),
            home: Scaffold(
              body: Builder(
                builder: (BuildContext context) => ElevatedButton(
                  key: const Key('open-sheet'),
                  onPressed: () async {
                    submitted = await showAddUrlSheet(context);
                  },
                  child: const Text('Open'),
                ),
              ),
            ),
          ),
        );

        await tester.tap(find.byKey(const Key('open-sheet')));
        await tester.pumpAndSettle();

        await tester.enterText(
          find.byKey(const Key('url-field')),
          'https://example.com/one.zip\nftp://bad/two.zip\nhttps://example.com/three.zip',
        );
        await tester.pump();

        expect(find.byKey(const Key('add-url-preview')), findsNothing);
        expect(
          find.textContaining('valid http(s) link'),
          findsOneWidget,
        );
        final buttonFinder = find.byKey(const Key('download-button'));
        expect(tester.widget<GPrimaryButton>(buttonFinder).onPressed, isNull);

        await tester.enterText(
          find.byKey(const Key('url-field')),
          'not-a-url\nftp://also-bad/x',
        );
        await tester.pump();
        expect(find.textContaining('valid http(s) links'), findsOneWidget);
        expect(tester.widget<GPrimaryButton>(buttonFinder).onPressed, isNull);

        // Dismiss sheet without submitting -> returns null.
        Navigator.of(tester.element(find.byKey(const Key('url-field')))).pop();
        await tester.pumpAndSettle();
        expect(submitted, isNull);
      },
    );

    testWidgets('initialText prefills and validates single or multi-line URLs', (
      WidgetTester tester,
    ) async {
      await tester.pumpWidget(
        MaterialApp(
          theme: GannetTheme.light(),
          home: Scaffold(
            body: Builder(
              builder: (BuildContext context) => ElevatedButton(
                key: const Key('open-sheet'),
                onPressed: () {
                  unawaited(
                    showAddUrlSheet(
                      context,
                      initialText:
                          'https://example.com/a.zip\nhttps://example.com/b.zip',
                    ),
                  );
                },
                child: const Text('Open'),
              ),
            ),
          ),
        ),
      );

      await tester.tap(find.byKey(const Key('open-sheet')));
      await tester.pumpAndSettle();

      final field = tester.widget<TextField>(find.byKey(const Key('url-field')));
      expect(
        field.controller?.text,
        'https://example.com/a.zip\nhttps://example.com/b.zip',
      );
      expect(find.text('2 links ready'), findsOneWidget);
      final button = tester.widget<GPrimaryButton>(
        find.byKey(const Key('download-button')),
      );
      expect(button.label, 'Download 2 files');
      expect(button.onPressed, isNotNull);
    });

    testWidgets('HomeScreen starts every submitted batch URL', (
      WidgetTester tester,
    ) async {
      final tempDir = Directory.systemTemp.createTempSync('readm_batch_home_');
      final calls = <_RunnerCall>[];
      final manager = DownloadManager(
        store: _FakeDownloadStore(tempDir),
        download: (
          uri, {
          required allocateName,
          onProgress,
          cancelToken,
          resume,
        }) {
          final call = _RunnerCall(uri: uri, allocateName: allocateName);
          calls.add(call);
          return call.completer.future;
        },
      );
      addTearDown(() {
        for (final call in calls) {
          if (!call.completer.isCompleted) {
            call.completer.completeError(const DownloadCancelledException());
          }
        }
        manager.dispose();
        if (tempDir.existsSync()) {
          tempDir.deleteSync(recursive: true);
        }
      });

      await tester.pumpWidget(GannetApp(manager: manager));

      await tester.tap(find.byKey(const Key('add-url-button')));
      await tester.pumpAndSettle();

      await tester.enterText(
        find.byKey(const Key('url-field')),
        'https://example.com/first.zip\nhttps://example.com/second.pdf\nhttps://example.com/third.mp3',
      );
      await tester.pump();
      await tester.tap(find.byKey(const Key('download-button')));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));

      expect(calls, hasLength(3));
      expect(
        calls.map((c) => c.uri.toString()).toList(),
        <String>[
          'https://example.com/first.zip',
          'https://example.com/second.pdf',
          'https://example.com/third.mp3',
        ],
      );
      expect(manager.items, hasLength(3));
    });
  });
}
