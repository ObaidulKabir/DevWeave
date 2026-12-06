# Build context: web/studio.  Serves the SPA and proxies API routes to the `api` service.
FROM node:22-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
# Empty = same-origin; nginx proxies API routes (see nginx.conf).
ARG VITE_API_BASE_URL=
ENV VITE_API_BASE_URL=$VITE_API_BASE_URL
# .git and the repo's VERSION file are not in the build context, so the DevWeave version and commit that
# Studio shows are passed in.
ARG VITE_BUILD_COMMIT=unknown
ENV VITE_BUILD_COMMIT=$VITE_BUILD_COMMIT
ARG VITE_DEVWEAVE_VERSION=
ENV VITE_DEVWEAVE_VERSION=$VITE_DEVWEAVE_VERSION
RUN npm run build

FROM nginx:1.27-alpine
# Links this package to the repository so the workflow token is allowed to push it.
LABEL org.opencontainers.image.source="https://github.com/ObaidulKabir/DevWeave"
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
