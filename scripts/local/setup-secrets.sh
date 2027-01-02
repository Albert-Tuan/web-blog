#!/usr/bin/env bash
# Nhập tương tác credential vào dotnet user-secrets của backend/WebBlog.Api.
# Không echosecret, không lưu vào file trong repo.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
PROJ="$ROOT/backend/WebBlog.Api/WebBlog.Api.csproj"
cd "$ROOT/backend/WebBlog.Api"
if ! grep -q 'UserSecretsId' WebBlog.Api.csproj; then
  dotnet user-secrets init --project "$PROJ" >/dev/null
fi
read_secret() {
  local prompt="$1" var="$2"
  printf '%s: ' "$prompt" >&2
  read -rs "$var"
  echo >&2
}
read_secret 'Google Client ID (Authentication__Google__ClientId)' GOOGLE_ID
read_secret 'Google Client Secret (Authentication__Google__ClientSecret)' GOOGLE_SECRET
dotnet user-secrets set 'Authentication:Google:ClientId' "$GOOGLE_ID" >/dev/null
dotnet user-secrets set 'Authentication:Google:ClientSecret' "$GOOGLE_SECRET" >/dev/null
unset GOOGLE_ID GOOGLE_SECRET

read_secret 'SMTP Host (Mail__Host) — để trống nếu chưa có' MAIL_HOST
if [ -n "$MAIL_HOST" ]; then
  dotnet user-secrets set 'Mail:Host' "$MAIL_HOST" >/dev/null
  read -rp 'SMTP Port (mặc định 587): ' MAIL_PORT
  dotnet user-secrets set 'Mail:Port' "${MAIL_PORT:-587}" >/dev/null
  read -rp 'SMTP Username: ' MAIL_USER
  dotnet user-secrets set 'Mail:Username' "$MAIL_USER" >/dev/null
  read_secret 'SMTP Password' MAIL_PASS
  dotnet user-secrets set 'Mail:Password' "$MAIL_PASS" >/dev/null
  unset MAIL_PASS
  read -rp 'SMTP From (email hiển thị người gửi): ' MAIL_FROM
  dotnet user-secrets set 'Mail:From' "$MAIL_FROM" >/dev/null
fi

echo "Đã lưu vào user-secrets của WebBlog.Api. Không in giá trị bí mật."
SEC="$HOME/.microsoft/usersecrets/$(grep -oP '(?<=<UserSecretsId>)[^<]+' "$ROOT/backend/WebBlog.Api/WebBlog.Api.csproj")/secrets.json"
if [ -f "$SEC" ]; then chmod 600 "$SEC"; fi
echo "Kiểm tra tên khóa (không lộ giá trị): dotnet user-secrets list | cut -d= -f1"
