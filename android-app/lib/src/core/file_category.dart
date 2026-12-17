/// Canonical download categories matching `CategoryTaxonomy` on Windows.
enum GFileCategory { general, documents, music, video, programs, compressed }

/// Classifies a filename or extension using Gannet's `CategoryTaxonomy` rules.
GFileCategory classifyFileExtension(String fileNameOrExtension) {
  final cleaned = fileNameOrExtension.trim().toLowerCase();
  if (cleaned.isEmpty) {
    return GFileCategory.general;
  }
  final dotIndex = cleaned.lastIndexOf('.');
  final ext = dotIndex >= 0 ? cleaned.substring(dotIndex + 1) : cleaned;

  const documents = <String>{
    'doc',
    'pdf',
    'xls',
    'xlsx',
    'ppt',
    'pptx',
    'txt',
    'rtf',
    'odt',
    'csv',
    'epub',
    'srt',
    'vtt',
    'sub',
    'ass',
  };
  const music = <String>{
    'mp3',
    'aac',
    'wma',
    'mid',
    'midi',
    'flac',
    'ogg',
    'wav',
    'm4a',
  };
  const video = <String>{
    'mp4',
    'mkv',
    'ts',
    'avi',
    'wmv',
    'mov',
    'flv',
    'webm',
    'mpg',
    'mpeg',
    'm4v',
  };
  const programs = <String>{'exe', 'msi', 'zip', 'cab', 'apk', 'dmg'};
  const compressed = <String>{'rar', '7z', 'gz', 'tar', 'bz2', 'xz', 'iso'};

  if (documents.contains(ext)) return GFileCategory.documents;
  if (music.contains(ext)) return GFileCategory.music;
  if (video.contains(ext)) return GFileCategory.video;
  if (programs.contains(ext)) return GFileCategory.programs;
  if (compressed.contains(ext)) return GFileCategory.compressed;
  return GFileCategory.general;
}

/// Human-readable label for a [GFileCategory].
String gFileCategoryLabel(GFileCategory category) {
  switch (category) {
    case GFileCategory.general:
      return 'General';
    case GFileCategory.documents:
      return 'Documents';
    case GFileCategory.music:
      return 'Music';
    case GFileCategory.video:
      return 'Video';
    case GFileCategory.programs:
      return 'Programs';
    case GFileCategory.compressed:
      return 'Compressed';
  }
}
