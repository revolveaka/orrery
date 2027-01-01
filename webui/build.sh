#!/bin/bash
set -e; cd "$(dirname "$0")"; rm -rf ../ui; mkdir -p ../ui; npx esbuild src/app.js --bundle --minify --format=esm --target=chrome110 --outfile=../ui/app.js --legal-comments=none; npx esbuild src/style.css --minify --outfile=../ui/style.css; cp src/index.html fonts/saira.woff2 ../ui/; ls -la ../ui
