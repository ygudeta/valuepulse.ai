# ValuePulse web app, served by Caddy (automatic HTTPS) which also routes /api to the API.
# Build context: frontend/ of the repository (+ guide/ as the named context "guide").
FROM node:22-bookworm AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY . .
# Help & docs: the user guide (guide/ of the repository, passed as the extra build context "guide" in compose.yml) is
# copied into the app by the Vite build (guide.plugin.ts → public/guide), so the docs match this version and work offline
COPY --from=guide . /guide
ENV VP_GUIDE_DIR=/guide
# the API is reached on the same host under /api (Caddy strips the prefix), like /local-api in development
ENV VITE_API_ROOT=/api
RUN npx vite build

FROM caddy:2.8.4
COPY --from=build /app/dist /srv
