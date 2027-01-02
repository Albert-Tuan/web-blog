#!/usr/bin/env bash
# Tạo Bootstrap Admin bằng CLI --task bootstrap-admin (không hardcode mật khẩu).
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
DLL="$ROOT/backend/WebBlog.Api/bin/Debug/net10.0/WebBlog.Api.dll"
if [ ! -f "$DLL" ]; then
  echo "Chưa build API. Chạy: dotnet build backend/WebBlog.Api/WebBlog.Api.csproj" >&2
  exit 1
fi
printf 'Bootstrap Admin Email: ' >&2; read -r ADMIN_EMAIL
printf 'Bootstrap Admin DisplayName [Quản trị viên]: ' >&2; read -r ADMIN_NAME
printf 'Bootstrap Admin Password (12-128 ky tu): ' >&2; read -rs ADMIN_PASS; echo >&2
ASPNETCORE_ENVIRONMENT=Development \
  ConnectionStrings__BlogDatabase='Data Source=real-services.db' \
  IdentityMail__PublicOrigin="${IdentityMail__PublicOrigin:-http://localhost:5173}" \
  BootstrapAdmin__Email="$ADMIN_EMAIL" \
  BootstrapAdmin__DisplayName="${ADMIN_NAME:-Quản trị viên}" \
  BootstrapAdmin__Password="$ADMIN_PASS" \
  dotnet "$DLL" --task bootstrap-admin
unset ADMIN_PASS
echo "Hoàn tất bootstrap-admin. Nếu mail chưa cấu hình, dùng /login -> Gửi lại thư sau khi cấu hình SMTP."
