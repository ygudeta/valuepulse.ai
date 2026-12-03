# ValuePulse web app, served by Caddy (automatic HTTPS) which also routes /api to the API.
# Build context: frontend/ of the repository.
FROM node:22-bookworm AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY . .
# the API is reached on the same host under /api (Caddy strips the prefix), like /local-api in development
ENV VITE_API_ROOT=/api
RUN npx vite build

FROM caddy:2.8.4
COPY --from=build /app/dist /srv
