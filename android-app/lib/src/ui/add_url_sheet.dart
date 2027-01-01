import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../core/url_utils.dart';
import 'download_list_filter.dart';
import 'theme/gannet_components.dart';
import 'theme/gannet_tokens.dart';

/// Opens the Add URL bottom sheet and returns the validated [Uri] list, or
/// `null` if dismissed.
Future<List<Uri>?> showAddUrlSheet(BuildContext context, {String? initialText}) {
  return GBottomSheet.show<List<Uri>>(
    context: context,
    builder: (_) => AddUrlSheet(initialText: initialText),
  );
}

/// Bottom sheet for validating, previewing, and submitting one or more
/// newline-separated download links.
class AddUrlSheet extends StatefulWidget {
  const AddUrlSheet({super.key, this.initialText});

  final String? initialText;

  @override
  State<AddUrlSheet> createState() => _AddUrlSheetState();
}

class _AddUrlSheetState extends State<AddUrlSheet> {
  final TextEditingController _controller = TextEditingController();
  List<Uri> _uris = const <Uri>[];
  String? _errorText;

  @override
  void initState() {
    super.initState();
    final initial = widget.initialText;
    if (initial != null) {
      _controller.text = initial;
      _applyValidation(initial);
    }
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  static ({List<Uri> uris, String? errorText}) _parseInput(String raw) {
    final lines = raw
        .split(RegExp(r'\r?\n'))
        .map((line) => line.trim())
        .where((line) => line.isNotEmpty)
        .toList(growable: false);
    if (lines.isEmpty) {
      return (uris: const <Uri>[], errorText: null);
    }

    final uris = <Uri>[];
    var invalidCount = 0;
    var firstInvalidLine = -1;
    for (var i = 0; i < lines.length; i++) {
      final normalized = normalizeLinkInput(lines[i]);
      final uri = parseDownloadUri(normalized);
      if (uri == null) {
        invalidCount++;
        if (firstInvalidLine == -1) {
          firstInvalidLine = i + 1;
        }
      } else {
        uris.add(uri);
      }
    }

    if (invalidCount > 0) {
      final errorText = lines.length == 1
          ? 'Enter a valid http(s) link'
          : (invalidCount == 1
              ? 'Line $firstInvalidLine is not a valid http(s) link'
              : '$invalidCount lines are not valid http(s) links');
      return (uris: const <Uri>[], errorText: errorText);
    }

    return (uris: uris, errorText: null);
  }

  void _applyValidation(String value) {
    final parsed = _parseInput(value);
    _uris = parsed.uris;
    _errorText = parsed.errorText;
  }

  void _onChanged(String value) {
    setState(() {
      _applyValidation(value);
    });
  }

  Future<void> _paste() async {
    final data = await Clipboard.getData(Clipboard.kTextPlain);
    if (!mounted) {
      return;
    }
    final text = data?.text;
    if (text != null) {
      _controller.text = text;
      _onChanged(text);
    }
  }

  void _submit() {
    final parsed = _parseInput(_controller.text);
    if (parsed.uris.isEmpty || parsed.errorText != null) {
      return;
    }
    FocusScope.of(context).unfocus();
    Navigator.of(context).pop(parsed.uris);
  }

  @override
  Widget build(BuildContext context) {
    final colors = GannetColors.of(context);
    final textTheme = Theme.of(context).textTheme;
    final uris = _uris;
    final isSingle = uris.length == 1;
    final singleUri = isSingle ? uris.single : null;
    final singlePreviewName =
        singleUri != null ? fileNameFromHeaders(url: singleUri) : null;
    final canSubmit = uris.isNotEmpty && _errorText == null;
    final buttonLabel =
        uris.length > 1 ? 'Download ${uris.length} files' : 'Download';

    return GBottomSheetFrame(
      title: 'Add URL',
      child: SingleChildScrollView(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          mainAxisSize: MainAxisSize.min,
          children: <Widget>[
            GInput(
              fieldKey: const Key('url-field'),
              controller: _controller,
              mono: true,
              labelText: 'Download link',
              hintText: 'https://example.com/file.zip',
              suffixIcon: IconButton(
                key: const Key('add-url-paste'),
                tooltip: 'Paste',
                icon: const Icon(Icons.content_paste),
                onPressed: _paste,
              ),
              keyboardType: TextInputType.multiline,
              textInputAction: TextInputAction.newline,
              minLines: 1,
              maxLines: 5,
              autocorrect: false,
              errorText: _errorText,
              autofocus: true,
              onChanged: _onChanged,
              onSubmitted: (_) {
                if (canSubmit) {
                  _submit();
                }
              },
            ),
            if (isSingle &&
                singleUri != null &&
                singlePreviewName != null) ...<Widget>[
              const SizedBox(height: GannetSpacing.md),
              Row(
                key: const Key('add-url-preview'),
                children: <Widget>[
                  Icon(
                    Icons.link,
                    size: GannetSpacing.lg,
                    color: colors.textSecondary,
                  ),
                  const SizedBox(width: GannetSpacing.sm),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: <Widget>[
                        Text(
                          singlePreviewName,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: textTheme.bodyMedium,
                        ),
                        Text(
                          '${singleUri.host} · ${gFileCategoryLabel(classifyFileExtension(singlePreviewName))}',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: GannetTypography.mono(
                            colors,
                            color: colors.textSecondary,
                            tabular: false,
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
            ] else if (uris.length > 1) ...<Widget>[
              const SizedBox(height: GannetSpacing.md),
              Row(
                key: const Key('add-url-preview'),
                children: <Widget>[
                  Icon(
                    Icons.link,
                    size: GannetSpacing.lg,
                    color: colors.textSecondary,
                  ),
                  const SizedBox(width: GannetSpacing.sm),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: <Widget>[
                        Text(
                          '${uris.length} links ready',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: textTheme.bodyMedium,
                        ),
                        Text(
                          uris
                              .map((uri) => fileNameFromHeaders(url: uri))
                              .join(', '),
                          maxLines: 2,
                          overflow: TextOverflow.ellipsis,
                          style: GannetTypography.mono(
                            colors,
                            color: colors.textSecondary,
                            tabular: false,
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
            ],
            const SizedBox(height: GannetSpacing.lg),
            GPrimaryButton(
              key: const Key('download-button'),
              expanded: true,
              label: buttonLabel,
              icon: const Icon(Icons.download),
              onPressed: canSubmit ? _submit : null,
            ),
          ],
        ),
      ),
    );
  }
}
