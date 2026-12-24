// Installs the DejaVu fonts of the test environment for the current user on Windows or macOS. Chrome maps
// serif, sans-serif and monospace to installed fonts only (see page-fonts.ts). Linux uses Fontconfig instead.
import { execFileSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync } from 'node:fs';
import { homedir } from 'node:os';
import { basename, join } from 'node:path';
import { hostPlatform, loadEnvironment } from './environment.ts';

const platform = hostPlatform();
if (platform === 'linux') {
  console.log('Fontconfig supplies the fonts on Linux; nothing to install.');
} else {
  const folder =
    platform === 'macos'
      ? join(homedir(), 'Library/Fonts')
      : join(process.env.LOCALAPPDATA ?? join(homedir(), 'AppData/Local'), 'Microsoft/Windows/Fonts');
  mkdirSync(folder, { recursive: true });
  const faces = loadEnvironment().families.flatMap((family) => [
    family.regular, family.bold, family.italic, family.boldItalic, ...(family.extraFaces ?? []),
  ]);
  let installed = 0;
  for (const face of faces) {
    const target = join(folder, basename(face));
    if (existsSync(target)) continue;
    copyFileSync(face, target);
    if (platform === 'windows') {
      const key = 'HKCU\\Software\\Microsoft\\Windows NT\\CurrentVersion\\Fonts';
      const name = `${basename(face, '.ttf')} (TrueType)`;
      execFileSync('reg', ['add', key, '/v', name, '/t', 'REG_SZ', '/d', target, '/f'], { stdio: 'ignore' });
    }
    installed++;
  }
  console.log(`Installed ${installed} of ${faces.length} fonts in ${folder}; the others were there already.`);
}
