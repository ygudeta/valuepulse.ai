# The base image of a sandbox: git, a headless browser on a virtual screen, a screen recorder and the egress proxy.
# Build from this folder:  docker build -t valuepulse/sandbox:1 .
# A project's own image starts FROM this one and adds its build tools.
FROM node:22-bookworm-slim
RUN apt-get update \
 && apt-get install -y --no-install-recommends ca-certificates curl git chromium ffmpeg xvfb xdotool procps fonts-liberation \
 && rm -rf /var/lib/apt/lists/* \
 && mkdir -p -m 1777 /tmp/.X11-unix
COPY egress-proxy.js /opt/vp/egress-proxy.js
USER 1000:1000
