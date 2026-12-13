'use strict';
const fs = require('node:fs');
const path = require('node:path');

// Use a local copy of the CT-003 web wallpaper for optional browser tests.
module.exports = function wallpaperFile(name) {
  const dir = process.env.CT003_WALLPAPER_DIR;
  if (!dir) throw new Error('Set CT003_WALLPAPER_DIR to the folder containing the CT-003 index.html. See README.md.');
  const file = path.resolve(dir, name);
  if (!fs.existsSync(file)) throw new Error('Missing CT-003 file: ' + file);
  return file;
};
