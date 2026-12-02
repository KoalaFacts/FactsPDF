export const WPT_REPO = 'https://github.com/web-platform-tests/wpt.git';
export const WPT_COMMIT = 'f86e0e67567fc204f9576937a6be62be508fd87b';

export const WPT_TEST_ROOTS = [
  'css',
  'html/rendering',
  'html/semantics',
  'html/syntax',
  'html/obsolete',
  'html/the-xhtml-syntax',
] as const;

export const WPT_SPARSE_PATHS = [
  ...WPT_TEST_ROOTS,
  'fonts',
  'images',
  'common',
  'media',
  'html/resources',
  'resources',
] as const;

export const WPT_AHEM_RELPATH = 'fonts/Ahem.ttf';
