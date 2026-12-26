// Minimal static file server for a published Blazor WebAssembly site (correct MIME for .wasm + SPA
// fallback to index.html). Used by run-fast.ps1 to serve the AOT-published output for full-speed testing,
// because `dotnet run` is always the slow interpreted runtime — AOT only exists in a publish.
//
//   node serve-static.js <wwwrootDir> [port]
const http = require('http');
const fs = require('fs');
const path = require('path');

const ROOT = path.resolve(process.argv[2] || '.');
const PORT = parseInt(process.argv[3] || '5200', 10);

const MIME = {
  '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css',
  '.json': 'application/json', '.wasm': 'application/wasm', '.dat': 'application/octet-stream',
  '.dll': 'application/octet-stream', '.blat': 'application/octet-stream', '.pdb': 'application/octet-stream',
  '.png': 'image/png', '.jpg': 'image/jpeg', '.svg': 'image/svg+xml', '.ico': 'image/x-icon',
  '.woff': 'font/woff', '.woff2': 'font/woff2', '.rom': 'application/octet-stream', '.bin': 'application/octet-stream',
};

http.createServer((req, res) => {
  const urlPath = decodeURIComponent(req.url.split('?')[0]);
  let file = path.join(ROOT, urlPath);
  if (urlPath === '/' || !fs.existsSync(file) || fs.statSync(file).isDirectory()) {
    // Real files 404; everything else falls back to the SPA entry point.
    if (!fs.existsSync(file) && path.extname(urlPath)) { res.writeHead(404); res.end(); return; }
    file = path.join(ROOT, 'index.html');
  }
  fs.readFile(file, (err, data) => {
    if (err) { res.writeHead(404); res.end(); return; }
    res.writeHead(200, { 'Content-Type': MIME[path.extname(file).toLowerCase()] || 'application/octet-stream' });
    res.end(data);
  });
}).listen(PORT, () => {
  console.log('Serving ' + ROOT);
  console.log('Full-speed (AOT) RetroCore at  http://localhost:' + PORT + '/');
  console.log('Press Ctrl+C to stop.');
});
