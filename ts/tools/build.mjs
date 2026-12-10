// 깜빡이 TS 판 만들기 (이 Windows PC 에서). build.ps1 이 빌드 작업 폴더에서 부른다.
//   node tools/build.mjs compile            TypeScript → build/app
//   node tools/build.mjs all --icons <폴더> --out <폴더>
//        win: Windows 앱 폴더 build/out/깜빡이 TS-win32-x64
//        mac: Apple Silicon 용 깜빡이 TS.app + 설치.sh → <out>/깜빡이_TS_mac.zip
// Mac 앱은 Electron 공식 Mac 빌드(zip)를 그대로 쓰고 이름·아이콘·우리 앱 파일만 바꿔 넣는다.
// (zip 을 Windows 에서 풀면 Mac 용 링크·실행 권한이 깨지므로, 풀지 않고 zip → zip 으로 옮겨 담는다)
import { spawnSync } from 'node:child_process';
import { cpSync, createWriteStream, existsSync, mkdirSync, readFileSync, readdirSync, renameSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { dirname, join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const root = dirname(dirname(fileURLToPath(import.meta.url)));
const pkg = JSON.parse(readFileSync(join(root, 'package.json'), 'utf8'));
const electronVersion = JSON.parse(readFileSync(join(root, 'node_modules/electron/package.json'), 'utf8')).version;
const koffiVersion = JSON.parse(readFileSync(join(root, 'node_modules/koffi/package.json'), 'utf8')).version;
const APP_NAME = '깜빡이 TS';
const BUNDLE_ID = 'local.blink.kkambbagi.ts';

const args = process.argv.slice(2);
const what = args[0] ?? 'all';
const opt = name => { const i = args.indexOf(name); return i >= 0 ? args[i + 1] : undefined; };
const iconDir = opt('--icons') ?? root;
const outDir = opt('--out') ?? join(root, 'dist');

const B = p => join(root, 'build', p);
const step = msg => console.log(`· ${msg}`);

function run(cmd, cmdArgs) {
    const r = spawnSync(cmd, cmdArgs, { cwd: root, stdio: 'inherit' });
    if (r.status !== 0) throw new Error(`${cmd} ${cmdArgs.join(' ')} 실패 (exit ${r.status})`);
}
const tsc = project => run(process.execPath, [join(root, 'node_modules/typescript/bin/tsc'), '-p', project]);

// ---------------- 1) TypeScript 컴파일 ----------------
function compile() {
    step('TypeScript 컴파일');
    rmSync(B('app'), { recursive: true, force: true });
    rmSync(B('ui'), { recursive: true, force: true });
    tsc('tsconfig.json');
    tsc('tsconfig.ui.json');
    mkdirSync(B('app/ui'), { recursive: true });
    for (const f of ['index.html', 'style.css']) cpSync(join(root, 'src/ui', f), B(`app/ui/${f}`));
    cpSync(B('ui/ui/app.js'), B('app/ui/app.js'));
    cpSync(join(iconDir, 'app.ico'), B('app/app.ico'));
}

// ---------------- 2) 앱 폴더 꾸리기 (플랫폼별 koffi 포함) ----------------
// koffi 는 실행에 필요한 .js/.cjs/.json 만, 플랫폼 패키지는 koffi.node 만 넣는다 (C 소스·문서 제외)
function copyFiltered(from, to, keep, skipTopDirs = []) {
    for (const name of readdirSync(from)) {
        const src = join(from, name), dst = join(to, name);
        if (statSync(src).isDirectory()) {
            if (!skipTopDirs.includes(name)) copyFiltered(src, dst, keep);
        } else if (keep(name)) {
            mkdirSync(to, { recursive: true });
            cpSync(src, dst);
        }
    }
}

function stage(triplet, koffiPlatformDir) {
    const dir = B(`stage-${triplet}`);
    rmSync(dir, { recursive: true, force: true });
    cpSync(B('app'), dir, { recursive: true });
    writeFileSync(join(dir, 'package.json'), JSON.stringify({
        name: pkg.name, productName: APP_NAME, version: pkg.version, description: pkg.description, author: 'blink', main: 'main.js'
    }, null, 2));
    copyFiltered(join(root, 'node_modules/koffi'), join(dir, 'node_modules/koffi'),
        n => /\.(c?js|json)$/.test(n) || n === 'LICENSE.txt', ['doc', 'lib', 'vendor']);
    copyFiltered(koffiPlatformDir, join(dir, `node_modules/@koromix/koffi-${triplet}`),
        n => n.endsWith('.node') || n === 'index.js' || n === 'package.json');
    return dir;
}

// ---------------- 3) Windows ----------------
async function buildWindows() {
    step('Windows 앱 꾸리기');
    const dir = stage('win32-x64', join(root, 'node_modules/@koromix/koffi-win32-x64'));
    const { packager } = await import('@electron/packager');
    const out = B('out');
    rmSync(join(out, `${APP_NAME}-win32-x64`), { recursive: true, force: true });
    const [appPath] = await packager({
        dir, out, platform: 'win32', arch: 'x64', electronVersion,
        name: APP_NAME, executableName: APP_NAME, appVersion: pkg.version, buildVersion: pkg.version,
        icon: join(iconDir, 'app.ico'), asar: false, prune: false, overwrite: true, quiet: true,
        win32metadata: { ProductName: APP_NAME, FileDescription: APP_NAME, InternalName: 'kkambbagi', OriginalFilename: `${APP_NAME}.exe`, CompanyName: '' }
    });
    // packager 는 한글 이름을 풀어 쓴 자모(NFD)로 만든다 → 보통 쓰는 모양(NFC)으로 이름을 바꾼다 (그래야 경로로 찾을 수 있다)
    const nfc = p => {
        for (const n of readdirSync(p)) if (n !== n.normalize('NFC')) renameSync(join(p, n), join(p, n.normalize('NFC')));
    };
    nfc(out);
    const fixed = join(out, `${APP_NAME}-win32-x64`);
    nfc(fixed);
    if (!existsSync(join(fixed, `${APP_NAME}.exe`))) throw new Error(`실행 파일이 없음: ${fixed} (packager 결과 ${appPath})`);
    // 화면 글자 번역 파일은 한국어·영어만 남긴다 (약 40MB 줄어듦)
    const locales = join(fixed, 'locales');
    for (const f of readdirSync(locales)) if (!['ko.pak', 'en-US.pak'].includes(f)) rmSync(join(locales, f));
    step(`Windows 앱: ${fixed}`);
    return fixed;
}

// ---------------- 4) Mac (Apple Silicon) ----------------
function koffiMacPackage() {
    const cache = B('cache');
    const dir = join(cache, `koffi-darwin-arm64-${koffiVersion}`);
    if (existsSync(join(dir, 'package/index.js'))) return join(dir, 'package');
    mkdirSync(dir, { recursive: true });
    step('koffi Mac(arm64) 실행 파일 받기');
    // npm 은 Windows 에서 .cmd 라 셸로 부른다 (인자는 고정 값뿐)
    const r = spawnSync(`npm pack @koromix/koffi-darwin-arm64@${koffiVersion} --silent --pack-destination "${dir}"`, { cwd: root, shell: true, encoding: 'utf8' });
    if (r.status !== 0) throw new Error('npm pack 실패: ' + r.stderr);
    const tgz = readdirSync(dir).find(f => f.endsWith('.tgz'));
    run('tar', ['-xzf', join(dir, tgz), '-C', dir]);
    return join(dir, 'package');
}

function plistSet(xml, key, value) {
    const re = new RegExp(`(<key>${key}</key>\\s*<string>)[^<]*(</string>)`);
    if (re.test(xml)) return xml.replace(re, `$1${value}$2`);
    return xml.replace(/<\/dict>\s*<\/plist>\s*$/, `\t<key>${key}</key>\n\t<string>${value}</string>\n</dict>\n</plist>\n`);
}

function readAll(stream) {
    return new Promise((resolve, reject) => {
        const parts = [];
        stream.on('data', d => parts.push(d));
        stream.on('end', () => resolve(Buffer.concat(parts)));
        stream.on('error', reject);
    });
}

async function buildMac() {
    step('Mac 앱 꾸리기');
    const dir = stage('darwin-arm64', koffiMacPackage());
    const { downloadArtifact } = require('@electron/get');
    const electronZip = await downloadArtifact({ version: electronVersion, platform: 'darwin', arch: 'arm64', artifactName: 'electron' });
    step(`Electron ${electronVersion} Mac 빌드: ${electronZip}`);

    const yauzl = require('yauzl'), yazl = require('yazl');
    const zipOut = join(outDir, '깜빡이_TS_mac.zip');
    mkdirSync(outDir, { recursive: true });
    rmSync(zipOut, { force: true });
    const zip = new yazl.ZipFile();
    const done = new Promise((resolve, reject) => {
        const ws = createWriteStream(zipOut);
        ws.on('close', resolve);
        ws.on('error', reject);
        zip.outputStream.pipe(ws);
    });

    const APP = `${APP_NAME}.app/`;
    const icns = readFileSync(join(iconDir, 'app.icns'));
    const zin = await new Promise((res, rej) => yauzl.open(electronZip, { lazyEntries: true }, (e, z) => e ? rej(e) : res(z)));
    const openStream = entry => new Promise((res, rej) => zin.openReadStream(entry, (e, s) => e ? rej(e) : res(s)));

    // Electron.app/… 을 깜빡이 TS.app/… 으로 옮겨 담는다 (링크·실행 권한은 원래 값 그대로)
    await new Promise((resolve, reject) => {
        zin.on('end', resolve);
        zin.on('error', reject);
        zin.on('entry', async entry => {
            try {
                const name = entry.fileName;
                if (!name.startsWith('Electron.app/') || name === 'Electron.app/Contents/Resources/default_app.asar') { zin.readEntry(); return; }
                const target = APP + name.slice('Electron.app/'.length);
                const mode = (entry.externalFileAttributes >>> 16) & 0xffff;
                const meta = { mtime: entry.getLastModDate(), ...(mode ? { mode } : {}) };
                if (name.endsWith('/')) {
                    zip.addEmptyDirectory(target, meta);
                } else if (name === 'Electron.app/Contents/Resources/electron.icns') {
                    zip.addBuffer(icns, target, meta);
                } else if (name === 'Electron.app/Contents/Info.plist') {
                    let xml = (await readAll(await openStream(entry))).toString('utf8');
                    if (!xml.includes('<plist')) throw new Error('Info.plist 가 XML 이 아님');
                    for (const [k, v] of [['CFBundleName', APP_NAME], ['CFBundleDisplayName', APP_NAME], ['CFBundleIdentifier', BUNDLE_ID],
                                          ['CFBundleShortVersionString', pkg.version], ['CFBundleVersion', pkg.version]])
                        xml = plistSet(xml, k, v);
                    zip.addBuffer(Buffer.from(xml, 'utf8'), target, meta);
                } else if ((mode & 0o170000) === 0o120000) {
                    zip.addBuffer(await readAll(await openStream(entry)), target, { ...meta, compress: false });   // 링크: 내용 = 가리키는 경로
                } else {
                    const s = await openStream(entry);
                    const ended = new Promise((r, j) => { s.on('end', r); s.on('error', j); });
                    zip.addReadStream(s, target, meta);
                    await ended;
                }
                zin.readEntry();
            } catch (e) { reject(e); }
        });
        zin.readEntry();
    });

    // 우리 앱 파일 → Contents/Resources/app/
    const walk = d => readdirSync(d).flatMap(n => statSync(join(d, n)).isDirectory() ? walk(join(d, n)) : [join(d, n)]);
    for (const f of walk(dir))
        zip.addFile(f, APP + 'Contents/Resources/app/' + relative(dir, f).split('\\').join('/'), { mode: 0o100644 });
    zip.addBuffer(Buffer.from(readFileSync(join(root, 'mac/설치.sh'), 'utf8').replace(/\r\n/g, '\n')), '설치.sh', { mode: 0o100755 });
    zip.end();
    await done;
    step(`Mac zip: ${zipOut} (${(statSync(zipOut).size / 1048576).toFixed(1)} MB)`);
}

// ---------------- 실행 ----------------
try {
    if (['compile', 'win', 'mac', 'all'].includes(what) === false) throw new Error('사용법: node tools/build.mjs [compile|win|mac|all]');
    compile();
    if (what === 'win' || what === 'all') await buildWindows();
    if (what === 'mac' || what === 'all') await buildMac();
} catch (e) {
    console.error('빌드 실패: ' + (e instanceof Error ? e.message : e));
    process.exit(1);
}
