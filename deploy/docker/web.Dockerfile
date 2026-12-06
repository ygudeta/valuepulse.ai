# ValuePulse web app, served by Caddy (automatic HTTPS for a domain) which also routes /api to the API.
# Build context: the repository root (the root .dockerignore sends only frontend/ and guide/), so the classic builder
# works too (no BuildKit-only features).
FROM node:22-bookworm AS build
WORKDIR /app
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/ .
# Help & docs: the user guide (guide/ of the repository) is copied into the app by the Vite build
# (guide.plugin.ts → public/guide), so the docs match this version and work offline
COPY guide/ /guide/
ENV VP_GUIDE_DIR=/guide
# the API is reached on the same host under /api (Caddy strips the prefix), like /local-api in development
ENV VITE_API_ROOT=/api
RUN npx vite build

FROM caddy:2.8.4
COPY --from=build /app/dist /srv
