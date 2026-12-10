# Renderers poppler (pdftoppm) and PDFium (pypdfium2), the page comparison and the defect self-test of
# scripts/render-compare.ps1. Everything is pinned: the base image by digest, the Debian packages by exact version, the
# Python packages by version and SHA-256 (requirements.txt). The network is needed only while building; the renderers and
# the comparison run with --network none.
#
# Updating: change the digest or a version, rebuild (the script tags the image by a hash of this folder), re-run the
# comparison and record the change in docs/sources-log.md. Debian keeps only the newest version of a point release in
# deb.debian.org: when the pinned poppler version disappears the build fails; pin the new version then.
FROM python:3.13-slim@sha256:168d3a5d10f2152f8e8d77b6843ac82c22a846cfefeef7afdf9aa630404e82a7

RUN apt-get update \
 && apt-get install -y --no-install-recommends \
      poppler-utils=25.03.0-5+deb13u4 \
      libpoppler147=25.03.0-5+deb13u4 \
 && rm -rf /var/lib/apt/lists/*

COPY requirements.txt /opt/render/requirements.txt
RUN pip install --no-cache-dir --disable-pip-version-check --require-hashes --only-binary=:all: -r /opt/render/requirements.txt

COPY *.py /opt/render/
RUN useradd --uid 10001 --no-create-home --shell /usr/sbin/nologin render
USER render
ENV PYTHONDONTWRITEBYTECODE=1
WORKDIR /opt/render
