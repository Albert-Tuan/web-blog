using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace WebBlog.Api.Migrations
{
    /// <inheritdoc />
    public partial class DevDiaryV12 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Cất thẻ JSON cũ trước khi bỏ cột; BlogModule.BackfillAsync đọc bảng này để tạo Tags/PostTags.
            migrationBuilder.Sql("""
                CREATE TABLE "__LegacyPostTags" ("PostId" INTEGER NOT NULL PRIMARY KEY, "TagsJson" TEXT NOT NULL);
                INSERT INTO "__LegacyPostTags" ("PostId", "TagsJson") SELECT "Id", "Tags" FROM "Posts";
                """);

            migrationBuilder.DropIndex(
                name: "IX_Posts_AuthorId",
                table: "Posts");

            migrationBuilder.DropIndex(
                name: "IX_Posts_PublishedAt",
                table: "Posts");

            // EF đoán nhầm thành đổi tên Tags → UpdatedAt; đây là hai cột không liên quan.
            migrationBuilder.DropColumn(name: "Tags", table: "Posts");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "Posts",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AlterColumn<DateTime>(
                name: "PublishedAt",
                table: "Posts",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "TEXT");

            migrationBuilder.AddColumn<int>(
                name: "CategoryId",
                table: "Posts",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAt",
                table: "Posts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPremium",
                table: "Posts",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SearchContent",
                table: "Posts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SearchExcerpt",
                table: "Posts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SearchTitle",
                table: "Posts",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "Posts",
                type: "TEXT",
                maxLength: 20,
                nullable: false,
                defaultValue: "Published");

            migrationBuilder.AddColumn<string>(
                name: "ThumbnailUrl",
                table: "Posts",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Posts",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "Categories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    NormalizedName = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false, defaultValue: ""),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 1)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Categories", x => x.Id);
                    table.CheckConstraint("CK_Categories_Description_Length", "length(\"Description\") <= 300");
                    table.CheckConstraint("CK_Categories_Name_Length", "length(\"Name\") BETWEEN 2 AND 80");
                    table.CheckConstraint("CK_Categories_NormalizedName_NotEmpty", "length(\"NormalizedName\") > 0");
                    table.CheckConstraint("CK_Categories_Version_Positive", "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");
                });

            migrationBuilder.CreateTable(
                name: "Comments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PostId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    AuthorName = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Body = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    SearchBody = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 1)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Comments", x => x.Id);
                    table.CheckConstraint("CK_Comments_Body_Length", "length(\"Body\") BETWEEN 1 AND 2000");
                    table.CheckConstraint("CK_Comments_UpdatedAt_After_CreatedAt", "\"UpdatedAt\" >= \"CreatedAt\"");
                    table.CheckConstraint("CK_Comments_Version_Positive", "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");
                    table.ForeignKey(
                        name: "FK_Comments_Posts_PostId",
                        column: x => x.PostId,
                        principalTable: "Posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Comments_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Contacts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false),
                    Subject = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Message = table.Column<string>(type: "TEXT", maxLength: 3000, nullable: false),
                    SearchText = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "New"),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 1)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contacts", x => x.Id);
                    table.CheckConstraint("CK_Contacts_Email_Length", "length(\"Email\") BETWEEN 1 AND 254");
                    table.CheckConstraint("CK_Contacts_Message_Length", "length(\"Message\") BETWEEN 10 AND 3000");
                    table.CheckConstraint("CK_Contacts_Name_Length", "length(\"Name\") BETWEEN 2 AND 80");
                    table.CheckConstraint("CK_Contacts_Status", "\"Status\" IN ('New', 'Read', 'Resolved')");
                    table.CheckConstraint("CK_Contacts_Subject_Length", "length(\"Subject\") BETWEEN 3 AND 150");
                    table.CheckConstraint("CK_Contacts_UpdatedAt_After_CreatedAt", "\"UpdatedAt\" >= \"CreatedAt\"");
                    table.CheckConstraint("CK_Contacts_Version_Positive", "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");
                });

            migrationBuilder.CreateTable(
                name: "PremiumPlans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Code = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    PriceVnd = table.Column<long>(type: "INTEGER", nullable: false),
                    DurationDays = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PremiumPlans", x => x.Id);
                    table.CheckConstraint("CK_PremiumPlans_DurationDays", "typeof(\"DurationDays\") = 'integer' AND \"DurationDays\" > 0");
                    table.CheckConstraint("CK_PremiumPlans_IsActive_Bool", "\"IsActive\" IN (0, 1)");
                    table.CheckConstraint("CK_PremiumPlans_PriceVnd", "typeof(\"PriceVnd\") = 'integer' AND \"PriceVnd\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "Tags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    NormalizedName = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tags", x => x.Id);
                    table.CheckConstraint("CK_Tags_Name_Length", "length(\"Name\") BETWEEN 1 AND 40");
                    table.CheckConstraint("CK_Tags_NormalizedName_NotEmpty", "length(\"NormalizedName\") > 0");
                });

            migrationBuilder.CreateTable(
                name: "Payments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrderRef = table.Column<string>(type: "TEXT", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    PlanId = table.Column<int>(type: "INTEGER", nullable: false),
                    ClientRequestId = table.Column<string>(type: "TEXT", nullable: false),
                    AmountVnd = table.Column<long>(type: "INTEGER", nullable: false),
                    DurationDays = table.Column<int>(type: "INTEGER", nullable: false),
                    Provider = table.Column<string>(type: "TEXT", nullable: false),
                    ProviderTxnId = table.Column<string>(type: "TEXT", nullable: true),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PaidAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 1)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payments", x => x.Id);
                    table.CheckConstraint("CK_Payments_AmountVnd", "typeof(\"AmountVnd\") = 'integer' AND \"AmountVnd\" >= 0");
                    table.CheckConstraint("CK_Payments_DurationDays", "typeof(\"DurationDays\") = 'integer' AND \"DurationDays\" > 0");
                    table.CheckConstraint("CK_Payments_Paid_Has_PaidAt", "(\"Status\" = 'Paid') = (\"PaidAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_Payments_PaidAt_After_CreatedAt", "\"PaidAt\" IS NULL OR \"PaidAt\" >= \"CreatedAt\"");
                    table.CheckConstraint("CK_Payments_Status", "\"Status\" IN ('Pending', 'Paid', 'Failed')");
                    table.CheckConstraint("CK_Payments_UpdatedAt_After_CreatedAt", "\"UpdatedAt\" >= \"CreatedAt\"");
                    table.CheckConstraint("CK_Payments_Version_Positive", "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");
                    table.ForeignKey(
                        name: "FK_Payments_PremiumPlans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "PremiumPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Payments_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PostTags",
                columns: table => new
                {
                    PostId = table.Column<int>(type: "INTEGER", nullable: false),
                    TagId = table.Column<int>(type: "INTEGER", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostTags", x => new { x.PostId, x.TagId });
                    table.CheckConstraint("CK_PostTags_Position_Range", "typeof(\"Position\") = 'integer' AND \"Position\" BETWEEN 1 AND 10");
                    table.ForeignKey(
                        name: "FK_PostTags_Posts_PostId",
                        column: x => x.PostId,
                        principalTable: "Posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PostTags_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Subscriptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PaymentId = table.Column<int>(type: "INTEGER", nullable: false),
                    StartsAt = table.Column<string>(type: "TEXT", nullable: false),
                    EndsAt = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subscriptions", x => x.Id);
                    table.CheckConstraint("CK_Subscriptions_EndsAt_After_StartsAt", "\"EndsAt\" > \"StartsAt\"");
                    table.ForeignKey(
                        name: "FK_Subscriptions_Payments_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "Payments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Categories",
                columns: new[] { "Id", "CreatedAt", "Description", "Name", "NormalizedName", "Version" },
                values: new object[] { 1, new DateTime(2026, 12, 21, 0, 0, 0, 0, DateTimeKind.Utc), "", "Chưa phân loại", "CHƯA PHÂN LOẠI", 1 });

            migrationBuilder.InsertData(
                table: "PremiumPlans",
                columns: new[] { "Id", "Code", "DurationDays", "IsActive", "Name", "PriceVnd" },
                values: new object[] { 1, "DD30", 30, true, "Premium 30 ngày", 29000L });

            // Bài cũ: ngày sửa bằng ngày đăng. Search* do backfill điền.
            migrationBuilder.Sql("""UPDATE "Posts" SET "UpdatedAt" = "PublishedAt";""");

            migrationBuilder.CreateIndex(
                name: "IX_Posts_Author_Updated",
                table: "Posts",
                columns: new[] { "AuthorId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Posts_Category",
                table: "Posts",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Posts_Status_Date_Id",
                table: "Posts",
                columns: new[] { "Status", "PublishedAt", "Id" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_Author_Length",
                table: "Posts",
                sql: "length(\"Author\") <= 254");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_Content_Length",
                table: "Posts",
                sql: "length(\"Content\") <= 100000");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_Excerpt_Length",
                table: "Posts",
                sql: "length(\"Excerpt\") <= 500");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_IsPremium_Bool",
                table: "Posts",
                sql: "\"IsPremium\" IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_Published_Has_Date",
                table: "Posts",
                sql: "\"Status\" <> 'Published' OR \"PublishedAt\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_Status_Enum",
                table: "Posts",
                sql: "\"Status\" IN ('Draft', 'Published', 'Hidden')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_Title_Length",
                table: "Posts",
                sql: "length(trim(\"Title\")) BETWEEN 1 AND 200");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_Version_Positive",
                table: "Posts",
                sql: "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");

            migrationBuilder.CreateIndex(
                name: "IX_Categories_NormalizedName",
                table: "Categories",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Comments_Post_Created_Id",
                table: "Comments",
                columns: new[] { "PostId", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Comments_User",
                table: "Comments",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_OrderRef",
                table: "Payments",
                column: "OrderRef",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payments_PlanId",
                table: "Payments",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_UserId_ClientRequestId",
                table: "Payments",
                columns: new[] { "UserId", "ClientRequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payments_UserId_CreatedAt",
                table: "Payments",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_Payments_Success",
                table: "Payments",
                columns: new[] { "Provider", "ProviderTxnId" },
                unique: true,
                filter: "\"Status\" = 'Paid' AND \"ProviderTxnId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PostTags_PostId_Position",
                table: "PostTags",
                columns: new[] { "PostId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PostTags_Tag_Post",
                table: "PostTags",
                columns: new[] { "TagId", "PostId" });

            migrationBuilder.CreateIndex(
                name: "IX_PremiumPlans_Code",
                table: "PremiumPlans",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_PaymentId",
                table: "Subscriptions",
                column: "PaymentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tags_NormalizedName",
                table: "Tags",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Posts_Categories_CategoryId",
                table: "Posts",
                column: "CategoryId",
                principalTable: "Categories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Theo docs/identity/schema.md: hoàn tác bằng bản sao lưu, không viết down migration cho dữ liệu.
            throw new NotSupportedException("Không hoàn tác được DevDiaryV12. Hãy khôi phục bản sao lưu database.");
        }
    }
}
