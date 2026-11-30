# Build context: web/studio.  Serves the SPA and proxies API routes to the `api` service.
FROM node:22-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
# Empty = same-origin; nginx proxies API routes (see nginx.conf).
ARG VITE_API_BASE_URL=
ENV VITE_API_BASE_URL=$VITE_API_BASE_URL
# .git is not in the build context, so the commit shown in the Studio footer is passed in.
ARG VITE_BUILD_COMMIT=unknown
ENV VITE_BUILD_COMMIT=$VITE_BUILD_COMMIT
RUN npm run build

FROM nginx:1.27-alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
