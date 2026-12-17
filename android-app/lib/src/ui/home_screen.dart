import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../core/shared_link.dart';
import '../data/download_manager.dart';
import '../data/download_settings_store.dart';
import '../data/download_store.dart';
import '../data/share_intent_bridge.dart';
import '../data/theme_settings_store.dart';
import '../data/update_controller.dart';
import '../data/update_installer.dart';
import '../data/update_service.dart';
import 'add_url_sheet.dart';
import 'download_details_sheet.dart';
import 'download_list_filter.dart';
import 'download_row.dart';
import 'qr_tools_screen.dart';
import 'settings_screen.dart';
import 'support_card.dart';
import 'theme/gannet_components.dart';
import 'theme/gannet_tokens.dart';
import 'update_banner.dart';

/// Main screen for adding download URLs, filtering downloads, and launching QR tools.
class HomeScreen extends StatefulWidget {
  const HomeScreen({
    super.key,
    required this.manager,
    this.scannerBuilder,
    this.themeController,
    this.concurrencyController,
    this.updateController,
    this.updateDownloads,
    this.launcher,
    this.shareIntents,
  });

  final DownloadManager manager;
  final ScannerBuilder? scannerBuilder;
  final ThemeModeController? themeController;
  final DownloadConcurrencyController? concurrencyController;
  final UpdateController? updateController;
  final UpdateDownloadController? updateDownloads;
  final UrlLauncher? launcher;
  final ShareIntentBridge? shareIntents;

  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  final TextEditingController _searchController = TextEditingController();
  final ScrollController _listController = ScrollController();
  bool _searchVisible = false;
  String _query = '';
  HomeStatusFilter _statusFilter = HomeStatusFilter.all;
  GFileCategory? _categoryFilter;
  String? _lastPruneKey;
  UpdateDownloadPhase _lastUpdateDownloadPhase = UpdateDownloadPhase.idle;
  StreamSubscription<SharedLinkPayload>? _shareSubscription;
  bool _isAddUrlSheetOpen = false;

  @override
  void initState() {
    super.initState();
    final concurrency = widget.concurrencyController;
    if (concurrency != null) {
      widget.manager.setMaxConcurrent(concurrency.value);
      concurrency.addListener(_onConcurrencyChanged);
    }
    widget.updateDownloads?.addListener(_onUpdateDownloadsChanged);
    widget.updateController?.addListener(_syncUpdatePruning);
    final controller = widget.updateController;
    if (controller != null && controller.phase == UpdateCheckPhase.idle) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted) {
          return;
        }
        if (controller.phase == UpdateCheckPhase.idle) {
          unawaited(controller.check().catchError((_) {}));
        }
      });
    }
    final shareIntents = widget.shareIntents;
    if (shareIntents != null) {
      _shareSubscription = shareIntents.links.listen(_handleSharedPayload);
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted) {
          return;
        }
        unawaited(_consumeInitialShare(shareIntents));
      });
    }
  }

  @override
  void didUpdateWidget(covariant HomeScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.concurrencyController != oldWidget.concurrencyController) {
      oldWidget.concurrencyController?.removeListener(_onConcurrencyChanged);
      final next = widget.concurrencyController;
      if (next != null) {
        widget.manager.setMaxConcurrent(next.value);
        next.addListener(_onConcurrencyChanged);
      }
    }
    if (widget.shareIntents != oldWidget.shareIntents) {
      unawaited(_shareSubscription?.cancel());
      _shareSubscription =
          widget.shareIntents?.links.listen(_handleSharedPayload);
    }
  }

  @override
  void dispose() {
    unawaited(_shareSubscription?.cancel());
    _shareSubscription = null;
    widget.concurrencyController?.removeListener(_onConcurrencyChanged);
    widget.updateDownloads?.removeListener(_onUpdateDownloadsChanged);
    widget.updateController?.removeListener(_syncUpdatePruning);
    _searchController.dispose();
    _listController.dispose();
    super.dispose();
  }

  void _onConcurrencyChanged() {
    final concurrency = widget.concurrencyController;
    if (concurrency != null) {
      widget.manager.setMaxConcurrent(concurrency.value);
    }
  }

  void _syncUpdatePruning() {
    final controller = widget.updateController;
    final downloads = widget.updateDownloads;
    if (controller == null || downloads == null) {
      return;
    }
    final available = controller.phase == UpdateCheckPhase.updateAvailable
        ? controller.release?.version
        : null;
    if (controller.phase != UpdateCheckPhase.updateAvailable &&
        controller.phase != UpdateCheckPhase.upToDate) {
      return;
    }
    final key = '${controller.phase.name}:${available?.display}';
    if (key == _lastPruneKey) {
      return;
    }
    _lastPruneKey = key;
    unawaited(
      downloads.pruneTo(
        controller.phase == UpdateCheckPhase.updateAvailable ? available : null,
      ),
    );
  }

  void _onUpdateDownloadsChanged() {
    if (!mounted) {
      return;
    }
    final d = widget.updateDownloads!;
    if (d.phase == _lastUpdateDownloadPhase) {
      return;
    }
    _lastUpdateDownloadPhase = d.phase;
    if (d.phase == UpdateDownloadPhase.ready) {
      final version = d.release?.version.display;
      if (version != null) {
        GSnackbar.show(context, 'Gannet $version is ready to install');
      }
    } else if (d.phase == UpdateDownloadPhase.failed &&
        d.errorMessage != null) {
      GSnackbar.show(context, d.errorMessage!, isError: true);
    }
  }

  Future<void> _consumeInitialShare(ShareIntentBridge shareIntents) async {
    final payload = await shareIntents.consumeInitial();
    if (!mounted || payload == null) {
      return;
    }
    _handleSharedPayload(payload);
  }

  void _handleSharedPayload(SharedLinkPayload payload) {
    if (!mounted) {
      return;
    }
    final link = extractSharedLink(payload.text);
    if (link == null) {
      return;
    }
    unawaited(_openAddUrlSheet(initialText: link));
  }

  bool _isSheetOrModalOpen() {
    if (_isAddUrlSheetOpen) {
      return true;
    }
    final route = ModalRoute.of(context);
    return route != null && !route.isCurrent;
  }

  Future<void> _openAddUrlSheet({String? initialText}) async {
    if (_isSheetOrModalOpen()) {
      return;
    }
    _isAddUrlSheetOpen = true;
    final List<Uri>? uris;
    try {
      uris = await showAddUrlSheet(context, initialText: initialText);
    } finally {
      _isAddUrlSheetOpen = false;
    }
    if (!mounted || uris == null || uris.isEmpty) {
      return;
    }
    for (final uri in uris) {
      _startDownload(uri, resetAndScroll: false);
    }
    _resetFiltersAndScrollToBottom();
  }

  Future<void> _promptAddUrl() => _openAddUrlSheet();

  void _startDownload(
    Uri uri, {
    String? preferredFileName,
    bool resetAndScroll = true,
  }) {
    widget.manager.start(uri, preferredFileName: preferredFileName);
    if (resetAndScroll) {
      _resetFiltersAndScrollToBottom();
    }
  }

  void _resetFiltersAndScrollToBottom() {
    setState(() {
      _statusFilter = HomeStatusFilter.all;
      _categoryFilter = null;
      _searchController.clear();
      _query = '';
    });
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || !_listController.hasClients) {
        return;
      }
      _listController.animateTo(
        _listController.position.maxScrollExtent,
        duration: const Duration(milliseconds: 180),
        curve: Curves.easeOut,
      );
    });
  }

  void _toggleSearch() {
    setState(() {
      _searchVisible = !_searchVisible;
      if (!_searchVisible) {
        _query = '';
        _searchController.clear();
      }
    });
  }

  Future<void> _openQrTools() async {
    final result = await Navigator.of(context).push<QrScanResult>(
      MaterialPageRoute<QrScanResult>(
        builder: (_) => QrToolsScreen(
          initialIndex: 0,
          initialUrl: '',
          scannerBuilder: widget.scannerBuilder,
        ),
      ),
    );

    if (!mounted || result == null || result.items.isEmpty) {
      return;
    }

    for (final item in result.items) {
      _startDownload(
        item.url,
        preferredFileName: item.fileName,
        resetAndScroll: false,
      );
    }
    _resetFiltersAndScrollToBottom();

    final String message;
    if (!result.fromGannet) {
      message = 'QR link added';
    } else {
      final count = result.items.length;
      final noun = count == 1 ? 'download' : 'downloads';
      final base = 'Gannet QR: $count $noun added';
      message = result.skipped > 0 ? '$base, ${result.skipped} skipped' : base;
    }
    GSnackbar.show(context, message);
  }

  Future<void> _openSaved(String id) async {
    try {
      await widget.manager.openSavedFile(id);
    } catch (error) {
      if (!mounted) {
        return;
      }
      final message = error is DownloadStorageException
          ? error.message
          : 'Could not open the file.';
      GSnackbar.show(context, message, isError: true);
    }
  }

  Future<void> _shareSaved(String id) async {
    try {
      await widget.manager.shareSavedFile(id);
    } catch (error) {
      if (!mounted) {
        return;
      }
      final message = error is DownloadStorageException
          ? error.message
          : 'Could not share the file.';
      GSnackbar.show(context, message, isError: true);
    }
  }

  Future<void> _copyLink(DownloadItem item) async {
    await Clipboard.setData(ClipboardData(text: item.url));
    if (!mounted) {
      return;
    }
    GSnackbar.show(context, 'Link copied');
  }

  void _showQr(DownloadItem item) {
    Navigator.of(context).push<void>(
      MaterialPageRoute<void>(
        builder: (_) => QrToolsScreen(
          initialIndex: 1,
          initialUrl: item.url,
          scannerBuilder: widget.scannerBuilder,
        ),
      ),
    );
  }

  Future<void> _removeWithConfirm(String id) async {
    final confirmed = await confirmRemoveDownload(context);
    if (!confirmed || !mounted) {
      return;
    }
    final record = widget.manager.remove(id);
    if (record == null) {
      return;
    }
    GSnackbar.show(
      context,
      'Download removed',
      duration: const Duration(seconds: 5),
      action: SnackBarAction(
        label: 'Undo',
        onPressed: () => widget.manager.restoreEntries(
          <({int index, DownloadItem item})>[record],
        ),
      ),
    );
  }

  void _clearFinishedWithUndo() {
    final removed = widget.manager.removeFinishedEntries();
    if (removed.isEmpty) {
      return;
    }
    GSnackbar.show(
      context,
      removed.length == 1
          ? '1 download removed'
          : '${removed.length} downloads removed',
      duration: const Duration(seconds: 5),
      action: SnackBarAction(
        label: 'Undo',
        onPressed: () => widget.manager.restoreEntries(removed),
      ),
    );
  }

  Future<void> _openCategorySheet() async {
    final items = widget.manager.items;
    final counts = <GFileCategory, int>{};
    for (final item in items) {
      final category = classifyFileExtension(item.fileName);
      counts[category] = (counts[category] ?? 0) + 1;
    }

    const categoryOptions = <(GFileCategory?, String, Key)>[
      (null, 'All', Key('category-option-all')),
      (GFileCategory.general, 'General', Key('category-option-general')),
      (GFileCategory.documents, 'Documents', Key('category-option-documents')),
      (GFileCategory.music, 'Music', Key('category-option-music')),
      (GFileCategory.video, 'Video', Key('category-option-video')),
      (GFileCategory.programs, 'Programs', Key('category-option-programs')),
      (
        GFileCategory.compressed,
        'Compressed',
        Key('category-option-compressed'),
      ),
    ];

    await GBottomSheet.show<void>(
      context: context,
      builder: (BuildContext sheetContext) {
        final colors = GannetColors.of(sheetContext);
        final textTheme = Theme.of(sheetContext).textTheme;

        return GBottomSheetFrame(
          title: 'Category',
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: categoryOptions.map(((GFileCategory?, String, Key) option) {
              final (category, label, key) = option;
              final selected = _categoryFilter == category;
              final count =
                  category == null ? items.length : (counts[category] ?? 0);

              return InkWell(
                key: key,
                borderRadius: GannetRadii.buttonBorder,
                onTap: () {
                  setState(() {
                    _categoryFilter = category;
                  });
                  Navigator.of(sheetContext).pop();
                },
                child: ConstrainedBox(
                  constraints: const BoxConstraints(
                    minHeight: GannetSpacing.minTouchTarget,
                  ),
                  child: Padding(
                    padding: const EdgeInsets.symmetric(
                      vertical: GannetSpacing.md,
                    ),
                    child: Row(
                      children: <Widget>[
                        if (selected)
                          Icon(
                            Icons.check,
                            size: 18,
                            color: colors.textPrimary,
                          )
                        else
                          const SizedBox(width: 18),
                        const SizedBox(width: GannetSpacing.md),
                        Expanded(
                          child: Text(
                            label,
                            style: textTheme.bodyLarge?.copyWith(
                              fontWeight: selected
                                  ? FontWeight.w600
                                  : FontWeight.w400,
                            ),
                          ),
                        ),
                        Text(
                          '$count',
                          style: GannetTypography.mono(
                            colors,
                            color: colors.textSecondary,
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              );
            }).toList(growable: false),
          ),
        );
      },
    );
  }

  String _headerLabel(DownloadCounts counts) {
    return switch (_statusFilter) {
      HomeStatusFilter.all => 'All downloads · ${counts.total}',
      HomeStatusFilter.downloading => 'Downloading · ${counts.running}',
      HomeStatusFilter.finished => 'Finished · ${counts.finished}',
      HomeStatusFilter.failed => 'Failed · ${counts.failed}',
    };
  }

  String _filteredEmptyTitle() {
    if (_query.trim().isNotEmpty) {
      return 'No matches for your search';
    }
    if (_statusFilter == HomeStatusFilter.downloading) {
      return 'Nothing downloading';
    }
    if (_statusFilter == HomeStatusFilter.finished) {
      return 'Nothing finished yet';
    }
    if (_statusFilter == HomeStatusFilter.failed) {
      return 'No failed downloads';
    }
    if (_categoryFilter != null) {
      return 'Nothing in this category';
    }
    return 'No downloads match your filters';
  }

  void _openSettings() {
    final controller = widget.themeController;
    if (controller == null) {
      return;
    }
    Navigator.of(context).push<void>(
      MaterialPageRoute<void>(
        builder: (_) => SettingsScreen(
          themeController: controller,
          concurrencyController: widget.concurrencyController,
          updateController: widget.updateController,
          updateDownloads: widget.updateDownloads,
          launcher: widget.launcher,
          onGetUpdate: _startUpdateDownload,
        ),
      ),
    );
  }

  void _startUpdateDownload(AppRelease release) {
    final apkUrl = release.apkUrl;
    if (apkUrl == null) return;
    final downloads = widget.updateDownloads;
    if (downloads == null) return;
    GSnackbar.show(context, 'Downloading Gannet ${release.version.display}');
    unawaited(downloads.start(release));
  }

  Future<void> _installUpdate() async {
    final downloads = widget.updateDownloads;
    if (downloads == null) return;
    final ok = await downloads.install();
    if (!ok && mounted) {
      GSnackbar.show(
        context,
        downloads.errorMessage ?? "Couldn't start the installer.",
        isError: true,
      );
    }
  }

  String _updateProgressText(UpdateDownloadController downloads) {
    final p = downloads.progress;
    return p == null
        ? 'Downloading update…'
        : 'Downloading update… ${(p * 100).round()}%';
  }

  Future<void> _openUpdateSheet(AppRelease release) {
    final downloads = widget.updateDownloads;
    final ready = downloads?.hasStagedFor(release.version) ?? false;
    final downloading = downloads != null &&
        downloads.isDownloading &&
        downloads.release?.version.display == release.version.display;
    return showUpdateAvailableSheet(
      context,
      release: release,
      launcher: widget.launcher,
      primaryLabel: ready ? 'Install update' : 'Get update',
      statusText: ready
          ? 'Update ready to install.'
          : (downloading ? _updateProgressText(downloads) : null),
      onPrimary: ready
          ? _installUpdate
          : ((release.apkUrl != null && downloads != null)
              ? () {
                  _startUpdateDownload(release);
                }
              : null),
    );
  }

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;

    return Scaffold(
      appBar: GTopBar(
        title: 'Gannet',
        automaticallyImplyLeading: false,
        actions: <Widget>[
          IconButton(
            key: const Key('home-search-button'),
            tooltip: 'Search downloads',
            icon: Icon(_searchVisible ? Icons.close : Icons.search),
            onPressed: _toggleSearch,
          ),
          IconButton(
            key: const Key('qr-tools-button'),
            tooltip: 'QR code tools',
            icon: const Icon(Icons.qr_code_2),
            onPressed: _openQrTools,
          ),
          if (widget.themeController != null)
            PopupMenuButton<String>(
              key: const Key('home-overflow-button'),
              tooltip: 'More options',
              onSelected: (String value) {
                if (value == 'settings') {
                  _openSettings();
                } else if (value == 'clearFinished') {
                  _clearFinishedWithUndo();
                }
              },
              itemBuilder: (BuildContext context) => <PopupMenuEntry<String>>[
                const PopupMenuItem<String>(
                  key: Key('home-menu-settings'),
                  value: 'settings',
                  child: Text('Settings'),
                ),
                if (widget.manager.hasFinished)
                  const PopupMenuItem<String>(
                    key: Key('home-clear-finished'),
                    value: 'clearFinished',
                    child: Text('Clear finished'),
                  ),
              ],
            ),
        ],
      ),
      body: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: <Widget>[
          Padding(
            padding: const EdgeInsets.fromLTRB(
              GannetSpacing.lg,
              GannetSpacing.lg,
              GannetSpacing.lg,
              0,
            ),
            child: SizedBox(
              height: GannetSpacing.minTouchTarget,
              child: GPrimaryButton(
                key: const Key('add-url-button'),
                expanded: true,
                borderRadius: GannetRadii.cardBorder,
                label: 'Add URL',
                icon: const Icon(Icons.add),
                onPressed: _promptAddUrl,
              ),
            ),
          ),
          if (_searchVisible)
            Padding(
              padding: const EdgeInsets.fromLTRB(
                GannetSpacing.lg,
                GannetSpacing.md,
                GannetSpacing.lg,
                0,
              ),
              child: GInput(
                fieldKey: const Key('home-search-field'),
                controller: _searchController,
                hintText: 'Search downloads',
                prefixIcon: const Icon(Icons.search),
                onChanged: (String value) {
                  setState(() {
                    _query = value;
                  });
                },
              ),
            ),
          if (widget.updateController != null)
            ListenableBuilder(
              listenable: Listenable.merge(<Listenable>[
                widget.updateController!,
                if (widget.updateDownloads != null) widget.updateDownloads!,
              ]),
              builder: (BuildContext context, _) {
                final controller = widget.updateController!;
                final release = controller.release;
                if (!controller.hasAvailableUpdate || release == null) {
                  return const SizedBox.shrink();
                }
                final downloads = widget.updateDownloads;
                final ready = downloads?.hasStagedFor(release.version) ?? false;
                final downloading = downloads != null &&
                    downloads.isDownloading &&
                    downloads.release?.version.display == release.version.display;
                return Padding(
                  padding: const EdgeInsets.fromLTRB(
                    GannetSpacing.lg,
                    GannetSpacing.md,
                    GannetSpacing.lg,
                    0,
                  ),
                  child: UpdateBanner(
                    release: release,
                    onGetUpdate: () => _openUpdateSheet(release),
                    onDismiss: controller.dismissCurrent,
                    actionLabel: ready
                        ? 'Install update'
                        : (downloading ? 'Downloading…' : 'Get update'),
                    actionEnabled: !downloading,
                    onAction: ready
                        ? () {
                            unawaited(_installUpdate());
                          }
                        : null,
                    statusText: ready
                        ? 'Update ready to install.'
                        : (downloading ? _updateProgressText(downloads) : null),
                  ),
                );
              },
            ),
          ListenableBuilder(
            listenable: widget.manager,
            builder: (BuildContext context, _) {
              final items = widget.manager.items;
              if (items.isEmpty) {
                return const SizedBox.shrink();
              }
              final counts = countDownloads(items);
              final isLargeText =
                  MediaQuery.textScalerOf(context).scale(1) > 1.5;
              final statusOptions = <GSegmentOption<HomeStatusFilter>>[
                GSegmentOption<HomeStatusFilter>(
                  value: HomeStatusFilter.all,
                  label: 'All',
                  count: counts.total,
                  itemKey: const Key('filter-all'),
                ),
                GSegmentOption<HomeStatusFilter>(
                  value: HomeStatusFilter.downloading,
                  label: 'Downloading',
                  count: counts.running,
                  itemKey: const Key('filter-downloading'),
                ),
                GSegmentOption<HomeStatusFilter>(
                  value: HomeStatusFilter.finished,
                  label: 'Finished',
                  count: counts.finished,
                  itemKey: const Key('filter-finished'),
                ),
                GSegmentOption<HomeStatusFilter>(
                  value: HomeStatusFilter.failed,
                  label: 'Failed',
                  count: counts.failed,
                  itemKey: const Key('filter-failed'),
                ),
              ];

              Widget buildSegments(
                List<GSegmentOption<HomeStatusFilter>> options,
              ) {
                return GFilterSegments<HomeStatusFilter>(
                  scrollable: false,
                  hideZeroCounts: true,
                  selected: _statusFilter,
                  onSelected: (HomeStatusFilter filter) {
                    setState(() {
                      _statusFilter = filter;
                    });
                  },
                  options: options,
                );
              }

              return Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: <Widget>[
                  Padding(
                    padding: const EdgeInsets.fromLTRB(
                      GannetSpacing.lg,
                      GannetSpacing.md,
                      GannetSpacing.lg,
                      0,
                    ),
                    child: isLargeText
                        ? Column(
                            mainAxisSize: MainAxisSize.min,
                            children: <Widget>[
                              buildSegments(statusOptions.sublist(0, 2)),
                              const SizedBox(height: GannetSpacing.sm),
                              buildSegments(statusOptions.sublist(2, 4)),
                            ],
                          )
                        : buildSegments(statusOptions),
                  ),
                  Padding(
                    padding: const EdgeInsets.fromLTRB(
                      GannetSpacing.lg,
                      GannetSpacing.md,
                      GannetSpacing.lg,
                      0,
                    ),
                    child: LayoutBuilder(
                      builder: (BuildContext context, BoxConstraints constraints) {
                        return Row(
                          children: <Widget>[
                            Expanded(
                              child: Text(
                                _headerLabel(counts),
                                style: textTheme.titleMedium,
                                softWrap: true,
                                overflow: TextOverflow.clip,
                              ),
                            ),
                            const SizedBox(width: GannetSpacing.sm),
                            if (isLargeText)
                              IconButton(
                                key: const Key('category-filter-button'),
                                tooltip: 'Category',
                                icon: const Icon(Icons.arrow_drop_down),
                                onPressed: _openCategorySheet,
                              )
                            else
                              ConstrainedBox(
                                constraints: BoxConstraints(
                                  maxWidth: constraints.maxWidth * 0.6,
                                ),
                                child: GSecondaryButton(
                                  key: const Key('category-filter-button'),
                                  label:
                                      'Category: ${_categoryFilter == null ? 'All' : gFileCategoryLabel(_categoryFilter!)}',
                                  icon: const Icon(Icons.arrow_drop_down),
                                  onPressed: _openCategorySheet,
                                ),
                              ),
                          ],
                        );
                      },
                    ),
                  ),
                  const SizedBox(height: GannetSpacing.sm),
                ],
              );
            },
          ),
          Expanded(
            child: ListenableBuilder(
              listenable: widget.manager,
              builder: (BuildContext context, _) {
                final items = widget.manager.items;
                if (items.isEmpty) {
                  return const SingleChildScrollView(
                    child: Padding(
                      padding: EdgeInsets.all(GannetSpacing.xl),
                      child: GEmptyState(
                        icon: Icons.folder_open_outlined,
                        title: 'No downloads yet',
                        subtitle: 'Tap Add URL, or the QR icon to scan.',
                      ),
                    ),
                  );
                }

                final filtered = filterDownloads(
                  items,
                  status: _statusFilter,
                  category: _categoryFilter,
                  query: _query,
                );
                if (filtered.isEmpty) {
                  return SingleChildScrollView(
                    child: Padding(
                      padding: const EdgeInsets.all(GannetSpacing.xl),
                      child: GEmptyState(
                        title: _filteredEmptyTitle(),
                        subtitle: null,
                        icon: Icons.search_off_outlined,
                        secondaryAction: GSecondaryButton(
                          key: const Key('empty-show-all'),
                          label: 'Show all',
                          onPressed: () {
                            setState(() {
                              _statusFilter = HomeStatusFilter.all;
                              _categoryFilter = null;
                              _query = '';
                              _searchController.clear();
                            });
                          },
                        ),
                      ),
                    ),
                  );
                }

                return ListView.separated(
                  controller: _listController,
                  padding: const EdgeInsets.fromLTRB(
                    GannetSpacing.lg,
                    GannetSpacing.sm,
                    GannetSpacing.lg,
                    GannetSpacing.lg,
                  ),
                  itemCount: filtered.length,
                  separatorBuilder: (_, _) =>
                      const SizedBox(height: GannetSpacing.sm),
                  itemBuilder: (BuildContext context, int index) {
                    final item = filtered[index];
                    if (item.status == DownloadStatus.completed &&
                        widget.manager.savedFileExists(item.id) == null) {
                      unawaited(widget.manager.ensureSavedFileChecked(item.id));
                    }
                    return DownloadRow(
                      item: item,
                      savedFileExists: item.status == DownloadStatus.completed
                          ? widget.manager.savedFileExists(item.id)
                          : null,
                      onTap: () => showDownloadDetails(
                        context,
                        widget.manager,
                        item.id,
                      ),
                      onPause: () => widget.manager.pause(item.id),
                      onResume: () => widget.manager.resume(item.id),
                      onCancel: () => widget.manager.cancel(item.id),
                      onRetry: () => widget.manager.retry(item.id),
                      onOpen: () => _openSaved(item.id),
                      onShare: () => _shareSaved(item.id),
                      onCopyLink: () => _copyLink(item),
                      onShowQr: () => _showQr(item),
                      onRemove: () => _removeWithConfirm(item.id),
                    );
                  },
                );
              },
            ),
          ),
          ListenableBuilder(
            listenable: widget.manager,
            builder: (BuildContext context, _) {
              final items = widget.manager.items;
              if (items.isEmpty) {
                return const SizedBox.shrink();
              }
              final counts = countDownloads(items);
              final parts = <String>[
                if (counts.running > 0) '${counts.running} running',
                if (counts.finished > 0) '${counts.finished} finished',
                if (counts.failed > 0) '${counts.failed} failed',
              ];

              return Container(
                decoration: BoxDecoration(
                  color: colors.panel,
                  border: Border(
                    top: BorderSide(
                      color: colors.hairline,
                      width: GannetSpacing.hairlineWidth,
                    ),
                  ),
                ),
                padding: EdgeInsets.fromLTRB(
                  GannetSpacing.lg,
                  GannetSpacing.sm,
                  GannetSpacing.lg,
                  GannetSpacing.sm + MediaQuery.paddingOf(context).bottom,
                ),
                child: Center(
                  child: Text(
                    parts.join(' · '),
                    key: const Key('home-status-strip'),
                    style: GannetTypography.tabularFigures(
                      textTheme.bodySmall!.copyWith(
                        color: colors.textSecondary,
                      ),
                    ),
                  ),
                ),
              );
            },
          ),
        ],
      ),
    );
  }
}
