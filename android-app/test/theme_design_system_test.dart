import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:readm/src/app.dart';
import 'package:readm/src/core/download_models.dart';
import 'package:readm/src/data/download_manager.dart';
import 'package:readm/src/data/download_store.dart';
import 'package:readm/src/data/state_store.dart';
import 'package:readm/src/data/theme_settings_store.dart';
import 'package:readm/src/ui/settings_screen.dart';
import 'package:readm/src/ui/theme/gannet_components.dart';
import 'package:readm/src/ui/theme/gannet_theme.dart';
import 'package:readm/src/ui/theme/gannet_tokens.dart';

class _StubDownloadStore implements DownloadStore {
  _StubDownloadStore(this.tempDir);

  final Directory tempDir;
  bool Function(String uri)? fileExistsHandler;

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
  Future<bool> fileExists(String uri) async =>
      fileExistsHandler?.call(uri) ?? true;
}

void main() {
  group('Gannet design tokens and ThemeData', () {
    test('dark and light color tokens match the exact specification', () {
      expect(GannetColors.dark.canvas, const Color(0xFF000000));
      expect(GannetColors.light.canvas, const Color(0xFFF6F7F9));
      expect(GannetColors.dark.panel, const Color(0xFF000000));
      expect(GannetColors.light.panel, const Color(0xFFFFFFFF));
      expect(GannetColors.dark.hairline, const Color(0x2EFFFFFF));
      expect(GannetColors.light.hairline, const Color(0x14000000));
      expect(GannetColors.dark.hairlineStrong, const Color(0x44FFFFFF));
      expect(GannetColors.light.hairlineStrong, const Color(0x1F000000));
      expect(GannetColors.dark.selected, const Color(0x22FFFFFF));
      expect(GannetColors.light.selected, const Color(0x0E000000));
      expect(GannetColors.dark.textPrimary, const Color(0xFFFFFFFF));
      expect(GannetColors.light.textPrimary, const Color(0xFF0D0F13));
      expect(GannetColors.dark.textSecondary, const Color(0xFFA9B1BD));
      expect(GannetColors.light.textSecondary, const Color(0xFF525B67));
      expect(GannetColors.dark.textMuted, const Color(0xFF77808D));
      expect(GannetColors.light.textMuted, const Color(0xFF6B7480));
      expect(GannetColors.dark.warning, const Color(0xFFE7B45C));
      expect(GannetColors.light.warning, const Color(0xFF8A5A00));
      expect(GannetColors.dark.complete, const Color(0xFFC9CFD8));
      expect(GannetColors.light.complete, const Color(0xFF424A55));
      expect(GannetColors.dark.error, const Color(0xFFF17A82));
      expect(GannetColors.light.error, const Color(0xFFC42131));
      expect(GannetColors.dark.primaryButtonStart, const Color(0xFFFFFFFF));
      expect(GannetColors.dark.primaryButtonEnd, const Color(0xFFE4E7EB));
      expect(GannetColors.light.primaryButtonStart, const Color(0xFF1C1F25));
      expect(GannetColors.light.primaryButtonEnd, const Color(0xFF0C0E12));
      expect(GannetColors.dark.primaryButtonText, const Color(0xFF0A0B0D));
      expect(GannetColors.light.primaryButtonText, const Color(0xFFFFFFFF));
    });

    test('radii, spacing, and type scale constants match specification', () {
      expect(GannetRadii.panel, 18);
      expect(GannetRadii.card, 12);
      expect(GannetRadii.row, 12);
      expect(GannetRadii.button, 10);
      expect(GannetRadii.input, 10);
      expect(GannetRadii.chip, 999);

      expect(GannetSpacing.s4, 4);
      expect(GannetSpacing.s8, 8);
      expect(GannetSpacing.s12, 12);
      expect(GannetSpacing.s16, 16);
      expect(GannetSpacing.s24, 24);
      expect(GannetSpacing.minTouchTarget, 48);
      expect(GannetSpacing.progressLineHeight, 3);

      expect(GannetTypography.metaSize, 12);
      expect(GannetTypography.bodySize, 14);
      expect(GannetTypography.rowTitleSize, 16);
      expect(GannetTypography.screenTitleSize, 20);
      expect(GannetTypography.displaySize, 24);

      final tabular = GannetTypography.tabularFigures(const TextStyle());
      expect(
        tabular.fontFeatures,
        contains(const FontFeature.tabularFigures()),
      );
    });

    test('dark and light ThemeData use Material3, zero elevation, and no blue',
        () {
      final dark = GannetTheme.dark();
      final light = GannetTheme.light();

      for (final theme in <ThemeData>[dark, light]) {
        expect(theme.useMaterial3, isTrue);
        expect(theme.appBarTheme.elevation, 0);
        expect(theme.cardTheme.elevation, 0);
        expect(theme.dialogTheme.elevation, 0);
        expect(theme.bottomSheetTheme.elevation, 0);
        expect(theme.snackBarTheme.elevation, 0);
        expect(theme.extension<GannetColors>(), isNotNull);
        expect(theme.colorScheme.primary, isNot(const Color(0xFF2563EB)));
      }

      expect(dark.scaffoldBackgroundColor, GannetColors.dark.canvas);
      expect(light.scaffoldBackgroundColor, GannetColors.light.canvas);
    });

    test('classifyFileExtension matches CategoryTaxonomy verbatim', () {
      expect(classifyFileExtension('report.pdf'), GFileCategory.documents);
      expect(classifyFileExtension('captions.srt'), GFileCategory.documents);
      expect(classifyFileExtension('captions.vtt'), GFileCategory.documents);
      expect(classifyFileExtension('track.flac'), GFileCategory.music);
      expect(classifyFileExtension('movie.mkv'), GFileCategory.video);
      expect(classifyFileExtension('bundle.zip'), GFileCategory.programs);
      expect(classifyFileExtension('app.apk'), GFileCategory.programs);
      expect(classifyFileExtension('disk.iso'), GFileCategory.compressed);
      expect(classifyFileExtension('archive.7z'), GFileCategory.compressed);
      expect(classifyFileExtension('readme.bin'), GFileCategory.general);
    });

    testWidgets(
      'GFileTypeTile maps pdf, mp3, mkv, exe, zip, rar, and bin to expected icons',
      (WidgetTester tester) async {
        const cases = <(String, IconData)>[
          ('a.pdf', Icons.description_outlined),
          ('a.mp3', Icons.music_note_outlined),
          ('a.mkv', Icons.videocam_outlined),
          ('a.exe', Icons.apps_outlined),
          ('a.zip', Icons.apps_outlined),
          ('a.rar', Icons.folder_zip_outlined),
          ('a.bin', Icons.insert_drive_file_outlined),
        ];

        for (final (fileName, expectedIcon) in cases) {
          await tester.pumpWidget(
            MaterialApp(
              theme: GannetTheme.dark(),
              home: Scaffold(body: GFileTypeTile(fileName: fileName)),
            ),
          );
          final icon = tester.widget<Icon>(find.byType(Icon));
          expect(icon.icon, expectedIcon, reason: 'Failed for $fileName');
        }
      },
    );
  });

  group('GannetMotion', () {
    testWidgets('returns 90/120/180ms normally and Duration.zero when disabled',
        (WidgetTester tester) async {
      late Duration q1, f1, m1;
      late Duration q2, f2, m2;

      await tester.pumpWidget(
        MediaQuery(
          data: const MediaQueryData(disableAnimations: false),
          child: Builder(
            builder: (context) {
              q1 = GannetMotion.quickOf(context);
              f1 = GannetMotion.fastOf(context);
              m1 = GannetMotion.menuOf(context);
              return const SizedBox.shrink();
            },
          ),
        ),
      );

      expect(q1, const Duration(milliseconds: 90));
      expect(f1, const Duration(milliseconds: 120));
      expect(m1, const Duration(milliseconds: 180));

      await tester.pumpWidget(
        MediaQuery(
          data: const MediaQueryData(disableAnimations: true),
          child: Builder(
            builder: (context) {
              q2 = GannetMotion.quickOf(context);
              f2 = GannetMotion.fastOf(context);
              m2 = GannetMotion.menuOf(context);
              return const SizedBox.shrink();
            },
          ),
        ),
      );

      expect(q2, Duration.zero);
      expect(f2, Duration.zero);
      expect(m2, Duration.zero);
    });
  });

  group('Shared Gannet UI components', () {
    testWidgets('GTopBar switches logo asset by brightness', (
      WidgetTester tester,
    ) async {
      await tester.pumpWidget(
        MaterialApp(
          theme: GannetTheme.light(),
          home: const Scaffold(appBar: GTopBar()),
        ),
      );
      var image = tester.widget<Image>(find.byType(Image));
      expect((image.image as AssetImage).assetName, GannetAssets.logoLight);

      await tester.pumpWidget(
        MaterialApp(
          theme: GannetTheme.dark(),
          darkTheme: GannetTheme.dark(),
          themeMode: ThemeMode.dark,
          home: const Scaffold(appBar: GTopBar()),
        ),
      );
      await tester.pumpAndSettle();
      image = tester.widget<Image>(find.byType(Image));
      expect((image.image as AssetImage).assetName, GannetAssets.logoDark);
    });

    testWidgets('buttons, input, segments, pills, tiles, progress, empty state, snackbar, sheet, and dialog render cleanly',
        (WidgetTester tester) async {
      var selectedSegment = 'all';
      var primaryTapped = false;
      var secondaryTapped = false;
      var ghostTapped = false;

      await tester.pumpWidget(
        MaterialApp(
          theme: GannetTheme.dark(),
          home: StatefulBuilder(
            builder: (context, setState) {
              return Scaffold(
                appBar: GTopBar(
                  actions: <Widget>[
                    IconButton(
                      tooltip: 'Settings',
                      onPressed: () {},
                      icon: const Icon(Icons.settings),
                    ),
                  ],
                ),
                body: SingleChildScrollView(
                  padding: const EdgeInsets.all(GannetSpacing.lg),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: <Widget>[
                      GPrimaryButton(
                        key: const Key('test-primary-btn'),
                        label: 'Primary',
                        icon: const Icon(Icons.add),
                        onPressed: () => primaryTapped = true,
                      ),
                      const SizedBox(height: GannetSpacing.sm),
                      GSecondaryButton(
                        key: const Key('test-secondary-btn'),
                        label: 'Secondary',
                        onPressed: () => secondaryTapped = true,
                      ),
                      const SizedBox(height: GannetSpacing.sm),
                      GGhostButton(
                        key: const Key('test-ghost-btn'),
                        label: 'Remove',
                        destructive: true,
                        onPressed: () => ghostTapped = true,
                      ),
                      const SizedBox(height: GannetSpacing.sm),
                      const GInput(
                        fieldKey: Key('test-ginput'),
                        labelText: 'URL',
                        hintText: 'https://example.com',
                        mono: true,
                      ),
                      const SizedBox(height: GannetSpacing.sm),
                      GFilterSegments<String>(
                        selected: selectedSegment,
                        onSelected: (value) {
                          setState(() {
                            selectedSegment = value;
                          });
                        },
                        options: const <GSegmentOption<String>>[
                          GSegmentOption<String>(
                            value: 'all',
                            label: 'All',
                            count: 3,
                            itemKey: Key('seg-all'),
                          ),
                          GSegmentOption<String>(
                            value: 'failed',
                            label: 'Failed',
                            count: 1,
                            itemKey: Key('seg-failed'),
                          ),
                        ],
                      ),
                      const SizedBox(height: GannetSpacing.sm),
                      const Wrap(
                        spacing: GannetSpacing.sm,
                        children: <Widget>[
                          GStatusPill(label: 'Running', tone: GStatusTone.running),
                          GStatusPill(
                            label: 'Complete',
                            tone: GStatusTone.complete,
                          ),
                          GStatusPill(label: 'Paused', tone: GStatusTone.warning),
                          GStatusPill(label: 'Failed', tone: GStatusTone.error),
                          GStatusPill(label: 'Cancelled', tone: GStatusTone.muted),
                        ],
                      ),
                      const SizedBox(height: GannetSpacing.sm),
                      const GFileTypeTile(fileName: 'installer.apk'),
                      const SizedBox(height: GannetSpacing.sm),
                      const GProgressLine(value: 0.5),
                      const SizedBox(height: GannetSpacing.sm),
                      const GProgressLine(),
                      const GEmptyState(
                        title: 'Nothing here',
                        subtitle: 'Add a URL to start.',
                        icon: Icons.inbox_outlined,
                      ),
                      ElevatedButton(
                        key: const Key('open-snackbar'),
                        onPressed: () => GSnackbar.show(context, 'Saved'),
                        child: const Text('Show snackbar'),
                      ),
                      ElevatedButton(
                        key: const Key('open-sheet'),
                        onPressed: () => GBottomSheet.show<void>(
                          context: context,
                          builder: (_) => const GBottomSheetFrame(
                            title: 'Details',
                            child: Text('Sheet body'),
                          ),
                        ),
                        child: const Text('Show sheet'),
                      ),
                      ElevatedButton(
                        key: const Key('open-dialog'),
                        onPressed: () => GDialog.show<void>(
                          context: context,
                          builder: (dialogContext) => GDialogFrame(
                            title: 'Confirm',
                            content: const Text('Dialog body'),
                            actions: <Widget>[
                              GGhostButton(
                                label: 'Close',
                                onPressed: () =>
                                    Navigator.of(dialogContext).pop(),
                              ),
                            ],
                          ),
                        ),
                        child: const Text('Show dialog'),
                      ),
                    ],
                  ),
                ),
              );
            },
          ),
        ),
      );

      expect(
        tester.getSize(find.byKey(const Key('test-primary-btn'))).height,
        greaterThanOrEqualTo(48),
      );
      expect(
        tester.getSize(find.byKey(const Key('test-secondary-btn'))).height,
        greaterThanOrEqualTo(48),
      );
      expect(
        tester.getSize(find.byKey(const Key('test-ghost-btn'))).height,
        greaterThanOrEqualTo(48),
      );

      await tester.tap(find.byKey(const Key('test-primary-btn')));
      await tester.tap(find.byKey(const Key('test-secondary-btn')));
      await tester.tap(find.byKey(const Key('test-ghost-btn')));
      expect(primaryTapped, isTrue);
      expect(secondaryTapped, isTrue);
      expect(ghostTapped, isTrue);

      await tester.tap(find.byKey(const Key('seg-failed')));
      await tester.pump(const Duration(milliseconds: 200));
      expect(selectedSegment, 'failed');

      expect(find.text('Running'), findsOneWidget);
      expect(find.text('Complete'), findsOneWidget);
      expect(find.text('Paused'), findsOneWidget);
      expect(find.text('Failed'), findsNWidgets(2));
      expect(find.text('Cancelled'), findsOneWidget);

      await tester.ensureVisible(find.byKey(const Key('open-snackbar')));
      await tester.tap(find.byKey(const Key('open-snackbar')));
      await tester.pump();
      expect(find.text('Saved'), findsOneWidget);
      ScaffoldMessenger.of(
        tester.element(find.byKey(const Key('open-snackbar'))),
      ).removeCurrentSnackBar();
      await tester.pump();

      await tester.ensureVisible(find.byKey(const Key('open-sheet')));
      await tester.tap(find.byKey(const Key('open-sheet')));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 300));
      expect(find.text('Sheet body'), findsOneWidget);
      Navigator.of(tester.element(find.text('Sheet body'))).pop();
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 300));

      await tester.ensureVisible(find.byKey(const Key('open-dialog')));
      await tester.tap(find.byKey(const Key('open-dialog')));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 300));
      expect(find.text('Dialog body'), findsOneWidget);
      await tester.tap(find.text('Close'));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 300));
      expect(find.text('Dialog body'), findsNothing);
    });
  });

  group('ThemeSettingsStore and SettingsScreen', () {
    late Directory tempDir;

    setUp(() async {
      tempDir = await Directory.systemTemp.createTemp('readm_theme_test_');
    });

    tearDown(() async {
      if (await tempDir.exists()) {
        await tempDir.delete(recursive: true);
      }
    });

    test('ThemeModeController loads defaults, persists, and reloads JSON',
        () async {
      final store = ThemeSettingsStore(
        StateStore(directoryProvider: () async => tempDir),
      );
      final controller = ThemeModeController(store: store);

      await controller.load();
      expect(controller.value, ThemeMode.system);

      await controller.setThemeMode(ThemeMode.dark);
      expect(controller.value, ThemeMode.dark);

      final reloaded = ThemeModeController(store: store);
      await reloaded.load();
      expect(reloaded.value, ThemeMode.dark);

      await reloaded.setThemeMode(ThemeMode.light);
      final reloadedLight = ThemeModeController(store: store);
      await reloadedLight.load();
      expect(reloadedLight.value, ThemeMode.light);

      controller.dispose();
      reloaded.dispose();
      reloadedLight.dispose();
    });

    test('ThemeSettingsStore falls back to system on corrupt JSON', () async {
      final file = File('${tempDir.path}/gannet_state.json');
      await file.writeAsString('{not-json');
      final store = ThemeSettingsStore(
        StateStore(directoryProvider: () async => tempDir),
      );

      expect(await store.loadThemeMode(), ThemeMode.system);
    });

    testWidgets('appearanceFirstFrame applies saved dark theme on first frame', (
      WidgetTester tester,
    ) async {
      late StateStore store;
      late ThemeModeController themeController;
      await tester.runAsync(() async {
        final seedStore = StateStore(directoryProvider: () async => tempDir);
        await seedStore.updateAppearance('dark');

        store = StateStore(directoryProvider: () async => tempDir);
        final initialState = await store.load();
        themeController = ThemeModeController(
          initialMode:
              ThemeSettingsStore.parseThemeMode(initialState.appearance),
          store: ThemeSettingsStore(store),
        );
        await themeController.load();
      });
      final manager = DownloadManager(
        store: _StubDownloadStore(tempDir),
        stateStore: store,
        download: (
          uri, {
          required allocateName,
          onProgress,
          cancelToken,
          resume,
        }) async {
          throw const DownloadCancelledException();
        },
      );

      addTearDown(() {
        manager.dispose();
        themeController.dispose();
      });

      await tester.pumpWidget(
        GannetApp(
          manager: manager,
          themeController: themeController,
        ),
      );

      expect(
        tester.widget<MaterialApp>(find.byType(MaterialApp)).themeMode,
        ThemeMode.dark,
      );
    });

    testWidgets('Home overflow opens Settings and theme mode switches live', (
      WidgetTester tester,
    ) async {
      final store = ThemeSettingsStore(
        StateStore(directoryProvider: () async => tempDir),
      );
      final themeController = ThemeModeController(store: store);
      final manager = DownloadManager(
        store: _StubDownloadStore(tempDir),
        download: (
          uri, {
          required allocateName,
          onProgress,
          cancelToken,
          resume,
        }) async {
          throw const DownloadCancelledException();
        },
      );

      addTearDown(() {
        manager.dispose();
        themeController.dispose();
      });

      await tester.pumpWidget(
        GannetApp(
          manager: manager,
          themeController: themeController,
        ),
      );

      await tester.tap(find.byKey(const Key('home-overflow-button')));
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('home-menu-settings')));
      await tester.pumpAndSettle();

      expect(find.text('Settings'), findsOneWidget);
      expect(find.byType(SettingsScreen), findsOneWidget);
      expect(find.byKey(const Key('theme-mode-setting')), findsOneWidget);
      expect(themeController.value, ThemeMode.system);

      await tester.tap(find.byKey(const Key('theme-mode-dark')));
      await tester.pumpAndSettle();
      expect(themeController.value, ThemeMode.dark);

      final app = tester.widget<MaterialApp>(find.byType(MaterialApp));
      expect(app.themeMode, ThemeMode.dark);

      await tester.tap(find.byKey(const Key('theme-mode-light')));
      await tester.pumpAndSettle();
      expect(themeController.value, ThemeMode.light);

      expect(
        find.byKey(const Key('settings-download-folder')),
        findsOneWidget,
      );
      expect(find.byKey(const Key('settings-licenses')), findsOneWidget);
      expect(find.byKey(const Key('settings-privacy')), findsOneWidget);
      expect(
        tester.getSize(find.byKey(const Key('settings-download-folder'))).height,
        56,
      );
      expect(
        tester.getSize(find.byKey(const Key('settings-licenses'))).height,
        56,
      );
      expect(
        tester.getSize(find.byKey(const Key('settings-privacy'))).height,
        56,
      );
      expect(find.text('Download/Gannet'), findsOneWidget);

      await tester.scrollUntilVisible(
        find.text('Version 1.0.10 (4)'),
        200,
        scrollable: find.byType(Scrollable).first,
      );
      expect(find.text('Version 1.0.10 (4)'), findsOneWidget);

      await tester.scrollUntilVisible(
        find.byKey(const Key('settings-licenses')),
        -200,
        scrollable: find.byType(Scrollable).first,
      );
      await tester.tap(find.byKey(const Key('settings-licenses')));
      await tester.pumpAndSettle();
      expect(find.byType(LicensePage), findsOneWidget);
    });

    testWidgets(
      'Home never shows back arrow after Settings theme switch or while Add URL sheet is open',
      (WidgetTester tester) async {
        final store = ThemeSettingsStore(
          StateStore(directoryProvider: () async => tempDir),
        );
        final themeController = ThemeModeController(store: store);
        final manager = DownloadManager(
          store: _StubDownloadStore(tempDir),
          download: (
            uri, {
            required allocateName,
            onProgress,
            cancelToken,
            resume,
          }) async {
            throw const DownloadCancelledException();
          },
        );

        addTearDown(() {
          manager.dispose();
          themeController.dispose();
        });

        await tester.pumpWidget(
          GannetApp(
            manager: manager,
            themeController: themeController,
          ),
        );

        expect(find.byIcon(Icons.arrow_back), findsNothing);

        await tester.tap(find.byKey(const Key('add-url-button')));
        await tester.pumpAndSettle();
        expect(find.byIcon(Icons.arrow_back), findsNothing);

        Navigator.of(
          tester.element(find.byKey(const Key('url-field'))),
        ).pop();
        await tester.pumpAndSettle();
        expect(find.byIcon(Icons.arrow_back), findsNothing);

        await tester.tap(find.byKey(const Key('home-overflow-button')));
        await tester.pumpAndSettle();
        await tester.tap(find.byKey(const Key('home-menu-settings')));
        await tester.pumpAndSettle();

        await tester.tap(find.byKey(const Key('theme-mode-dark')));
        await tester.pumpAndSettle();

        Navigator.of(tester.element(find.byType(SettingsScreen))).pop();
        await tester.pumpAndSettle();

        expect(find.byIcon(Icons.arrow_back), findsNothing);
      },
    );
  });
}
