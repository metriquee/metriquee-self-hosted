# Build the dashboard, then serve the static bundle with nginx.
# The Query API base URL is baked at build time (browser → host-published query-api).
FROM node:22-alpine AS build
WORKDIR /app
COPY package.json package-lock.json* ./
RUN npm ci || npm install
COPY . .
ARG VITE_QUERY_API_BASE=http://localhost:5001
ENV VITE_QUERY_API_BASE=$VITE_QUERY_API_BASE
RUN npm run build

FROM nginx:alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
