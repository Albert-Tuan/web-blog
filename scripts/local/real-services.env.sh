# ============================================================================
# TV1 REAL SERVICE ACCEPTANCE — local env loader (KHÔNG chứa credential)
# Cách dùng: source scripts/local/real-services.env.sh
# Mọi secret phải nằm trong:
#   (a) dotnet user-secrets của backend/WebBlog.Api (khuyến nghị), HOẶC
#   (b) export biến môi trường trong shell hiện tại trước khi source script này.
# Không ghi secret vào file này, không commit .env thật.
# ============================================================================

: "${TV1_DB_NAME:=real-services.db}"
export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS="http://localhost:5080"

# DB riêng cho lượt nghiệm thu, nằm ở content root backend/WebBlog.Api.
export ConnectionStrings__BlogDatabase="Data Source=${TV1_DB_NAME}"

# Origin SPA: dùng làm link /verify-email#token=..., redirect cuối Google va VNPAY return.
# Google Authorized redirect URI (Google Cloud Console) KHÔNG phải origin SPA mà là
# http://localhost:5080/signin-google (IdentityModule.AddGoogle: CallbackPath cố định).
export IdentityMail__PublicOrigin="${IdentityMail__PublicOrigin:-http://localhost:5173}"
export GoogleAuth__SiteOrigin="${GoogleAuth__SiteOrigin:-http://localhost:5173}"
export PublicOrigin="${PublicOrigin:-http://localhost:5173}"

# CORS: khớp frontend Vite (5173).
export Cors__AllowedOrigins__0="http://localhost:5173"
export Cors__AllowedOrigins__1="http://127.0.0.1:5173"

# DataProtection keys riêng cho worktree này (tạo thư mục, không commit).
export Storage__KeysRoot="${Storage__KeysRoot:-$PWD/backend/WebBlog.Api/App_Data/keys}"
mkdir -p "$Storage__KeysRoot"

# Frontend (nếu chạy trực tiếp không qua proxy).
export VITE_API_BASE_URL="${VITE_API_BASE_URL:-http://localhost:5080/api}"
export VITE_PROXY_TARGET="${VITE_PROXY_TARGET:-http://localhost:5080}"

echo "[tv1-local] env sẵn sàng: DB=$TV1_DB_NAME, backend=$ASPNETCORE_URLS, SPA=$IdentityMail__PublicOrigin"
echo "[tv1-local] Google configured: ${Authentication__Google__ClientId:+CÓ (từ env/user-secrets)}${Authentication__Google__ClientId:-CHƯA}"
echo "[tv1-local] SMTP configured: ${Mail__Host:+CÓ (từ env/user-secrets)}${Mail__Host:-CHƯA}"
