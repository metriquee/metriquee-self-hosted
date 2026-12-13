# Build the dashboard, then serve the static bundle with nginx, which also
# proxies /api/ to the query-api container (see nginx.conf).
#
# Nothing about the API host is baked in: the bundle calls its own origin, so one
# image works from localhost and from any LAN address without rebuilding.
FROM node:22-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
# `npm ci` only — never fall back to `npm install`. The fallback silently
# re-resolves the dependency tree, so two builds of the same commit could ship
# different bundles.
RUN npm ci
COPY . .
RUN npm run build

# The unprivileged variant runs as uid 101 and listens on 8080; compose also gives it
# a read-only root filesystem (only /tmp and /etc/nginx/conf.d are writable).
FROM nginxinc/nginx-unprivileged:alpine

# nginx.conf is a template: the official entrypoint runs envsubst over
# /etc/nginx/templates/*.template at container start and writes the result to
# /etc/nginx/conf.d/default.conf. That makes the API upstream a runtime setting,
# so pointing the dashboard at a different Query API is a restart, not a rebuild.
#
# ENVSUBST_FILTER pins substitution to just these names — without it envsubst
# would also eat nginx's own $host / $request_uri / $scheme variables.
ENV QUERY_API_UPSTREAM=http://query-api:8080 \
    INGEST_API_UPSTREAM=http://ingest-api:8080 \
    NGINX_RESOLVER=127.0.0.11 \
    NGINX_ENVSUBST_FILTER="^(QUERY_API_UPSTREAM|INGEST_API_UPSTREAM|NGINX_RESOLVER)\$"

# The build this image is. The SPA shows the *Query API's* version (one source of
# truth for the running stack), so these are here for `docker exec` / inspection
# only — the ENVSUBST_FILTER above keeps them out of the nginx config.
ARG APP_VERSION=0.0.0-dev
ARG GIT_SHA=unknown
ENV METRIQUEE_VERSION=${APP_VERSION} \
    METRIQUEE_REVISION=${GIT_SHA}

COPY nginx.conf /etc/nginx/templates/default.conf.template
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 8080
