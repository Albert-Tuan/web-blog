# Hai image từ một file: "api" chạy ASP.NET Core, "web" phục vụ React và chuyển /api về api.

FROM node:24-alpine AS web-build
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci
COPY index.html vite.config.js ./
COPY public ./public
COPY src ./src
ENV VITE_API_BASE_URL=/api
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build
WORKDIR /src
COPY backend/WebBlog.Api/WebBlog.Api.csproj ./
RUN dotnet restore
COPY backend/WebBlog.Api ./
RUN dotnet publish -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS api
WORKDIR /app
COPY --from=api-build /app ./
# Tạo sẵn thư mục dữ liệu thuộc user không đặc quyền; volume mới sẽ kế thừa quyền này.
RUN mkdir -p /data/db /data/media /data/keys && chown -R $APP_UID /data
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "WebBlog.Api.dll"]

FROM caddy:2-alpine AS web
COPY deploy/Caddyfile /etc/caddy/Caddyfile
COPY --from=web-build /src/dist /srv
