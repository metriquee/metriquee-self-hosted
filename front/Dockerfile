# Build the dashboard, then serve the static bundle with nginx, which also
# proxies /api/ to the query-api container (see nginx.conf).
#
# Nothing about the API host is baked in: the bundle calls its own origin, so one
# image works from localhost and from any LAN address without rebuilding.
FROM node:22-alpine AS build
WORKDIR /app
COPY package.json package-lock.json* ./
RUN npm ci || npm install
COPY . .
RUN npm run build

FROM nginx:alpine

# nginx.conf is a template: the official entrypoint runs envsubst over
# /etc/nginx/templates/*.template at container start and writes the result to
# /etc/nginx/conf.d/default.conf. That makes the API upstream a runtime setting,
# so pointing the dashboard at a different Query API is a restart, not a rebuild.
#
# ENVSUBST_FILTER pins substitution to just these two names — without it envsubst
# would also eat nginx's own $host / $request_uri / $scheme variables.
ENV QUERY_API_UPSTREAM=http://query-api:8080 \
    NGINX_RESOLVER=127.0.0.11 \
    NGINX_ENVSUBST_FILTER="^(QUERY_API_UPSTREAM|NGINX_RESOLVER)\$"

COPY nginx.conf /etc/nginx/templates/default.conf.template
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
