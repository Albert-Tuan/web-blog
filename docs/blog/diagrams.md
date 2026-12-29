# Sơ đồ thiết kế Blog (TV2)

## 1. ERD dữ liệu Blog & liên kết Identity

```mermaid
erDiagram
    Users o|--o{ Posts : "AuthorId (SetNull)"
    Categories ||--o{ Posts : "CategoryId (Restrict)"
    Posts ||--o{ Comments : "PostId (Restrict)"
    Users ||--o{ Comments : "UserId (Restrict)"
    Posts ||--o{ PostTags : "PostId (Cascade)"
    Tags ||--o{ PostTags : "TagId (Restrict)"

    Categories {
        int Id PK
        string Name
        string NormalizedName UK
        string Description
        datetime CreatedAt
        int Version
    }
    Posts {
        int Id PK
        int AuthorId FK
        int CategoryId FK
        string Title
        string Excerpt
        string Content
        string Author
        string Status
        bool IsPremium
        string ThumbnailUrl
        datetime PublishedAt
        datetime UpdatedAt
        datetime DeletedAt
        int Version
    }
    Tags {
        int Id PK
        string Name
        string NormalizedName UK
    }
    PostTags {
        int PostId PK_FK
        int TagId PK_FK
        int Position
    }
    Comments {
        int Id PK
        int PostId FK
        int UserId FK
        string AuthorName
        string Body
        datetime CreatedAt
        datetime UpdatedAt
        datetime DeletedAt
        int Version
    }
```

## 2. Activity: Đăng bài & xuất bản bài Premium an toàn

```mermaid
flowchart TD
    A(["Bắt đầu soạn bài"]) --> B["Nhập tiêu đề, tóm tắt, danh mục, thẻ (0–10), ảnh & nội dung"]
    B --> C{"Admin bật Premium cho bài mới?"}
    C -- "Không" --> D["POST /api/posts (Draft hoặc Published)"]
    C -- "Có" --> E["Bước 1: POST /api/posts với status = Draft"]
    E --> F["Bước 2: PUT /api/admin/posts/{id}/premium (isPremium = true, version)"]
    F --> G{"Thành công?"}
    G -- "Lỗi" --> H["Giữ nguyên Draft, báo rõ bước cần thử lại ở /blog/{id}/edit"]
    G -- "OK" --> I{"Người dùng chọn xuất bản?"}
    I -- "Có" --> J["Bước 3: PUT /api/admin/posts/{id} với status = Published & version mới"]
    I -- "Không" --> K(["Kết thúc: bài nằm ở Draft Premium"])
    D --> L["Server lọc HTML allowlist, trích Search*, lưu Tags/PostTags trong BEGIN IMMEDIATE"]
    J --> L
    L --> M(["Hoàn tất: không bao giờ lộ toàn văn miễn phí"])
```

## 3. Sequence: Tìm kiếm, đọc toàn văn & bình luận bài Premium

```mermaid
sequenceDiagram
    actor U as Người dùng / Khách
    participant FE as React (Blog / PostDetail)
    participant API as PostsController & CommentsController
    participant PR as IPremiumReader (TV3)
    participant DB as SQLite (BlogDbContext)

    U->>FE: Mở /blog/:id hoặc GET /api/posts?search=...
    FE->>API: GET /api/posts/{id}
    API->>DB: Tìm bài Published & DeletedAt == null
    alt Bài Draft / Hidden / Deleted
        DB-->>API: null
        API-->>FE: 404 Not Found
    else Bài tồn tại
        alt Miễn phí / Admin / Đúng tác giả
            API-->>FE: 200 PostDetail (canReadFull = true, content HTML)
        else Khách chưa đăng nhập
            API-->>FE: 200 PostDetail (canReadFull = false, content = null)
        else User đăng nhập đọc bài Premium của người khác
            API->>PR: ActiveUntilAsync(userId, nowUtc)
            alt Reader lỗi / không phản hồi
                PR-->>API: Exception
                API-->>FE: 503 Service Unavailable (không fallback mở bài)
            else activeUntil > nowUtc
                API-->>FE: 200 PostDetail (canReadFull = true, Cache-Control: private, no-store)
            else null hoặc activeUntil <= nowUtc
                API-->>FE: 200 Preview (canReadFull = false, content = null, CTA /premium)
            end
        end
    end
```
