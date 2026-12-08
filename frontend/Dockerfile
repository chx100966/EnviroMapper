# EnviroMapper web app: the React build behind nginx (unprivileged) on 8080. Build context: frontend/
#   docker build -t enviromapper/frontend frontend
FROM node:24-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.31.7-alpine
# Where nginx forwards /api. In AWS CloudFront sends /api/* straight to the API, so this is only a
# fallback; host networking makes the API 127.0.0.1:8081 there. docker-compose.yml sets http://api:8081.
ENV API_UPSTREAM=http://127.0.0.1:8081
COPY nginx.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 8080
