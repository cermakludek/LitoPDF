# pdf.js renderer of scripts/render-compare.ps1. Pinned: the Node LTS image by digest, every npm package by the version and
# integrity hash in package-lock.json (npm ci). The network is needed only while building; rendering runs with --network none.
#
# Updating: change the versions in package.json, refresh the lock file in the same image
#   docker run --rm -v "$PWD:/w" -w /w <this FROM image> npm install --package-lock-only --ignore-scripts
# rebuild (the script tags the image by a hash of this folder), re-run the comparison and record it in docs/sources-log.md.
FROM node:26-slim@sha256:d1bc497dd8ceb2b022365a924f667bca16d1cfe64079911ede70f426a8346818

WORKDIR /opt/render
COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts --no-audit --no-fund --omit=dev && npm cache clean --force
COPY render.mjs ./
USER node
ENV NODE_ENV=production
