using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace WebBlog.Api.Migrations
{
    /// <inheritdoc />
    public partial class P5GooglePasswordlessAndExternalLogins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "PasswordHash",
                table: "Users",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT");

            migrationBuilder.AddColumn<string>(
                name: "Address",
                table: "Users",
                type: "TEXT",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BirthYear",
                table: "Users",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAt",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                table: "Users",
                type: "TEXT",
                maxLength: 80,
                nullable: false,
                defaultValue: "");

            // Backfill DisplayName cho user cũ trước khi áp CHECK constraint.
            // Quy tắc TL: 'Thành viên ' || Id (Id không liên tiếp vẫn hợp lệ).
            migrationBuilder.Sql("UPDATE \"Users\" SET \"DisplayName\" = 'Thành viên ' || \"Id\" WHERE \"DisplayName\" = '' OR length(\"DisplayName\") < 2;");

            migrationBuilder.AddColumn<bool>(
                name: "EmailConfirmed",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // F0 legacy accounts không có bằng chứng xác minh email: mặc định false (cột đã ở false),
            // bắt buộc xác nhận email qua resend/verify trước khi đăng nhập. Không tự đặt true.

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.Sql("UPDATE \"Users\" SET \"IsActive\" = 1;");

            migrationBuilder.AddColumn<string>(
                name: "PhoneNumber",
                table: "Users",
                type: "TEXT",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RoleId",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("UPDATE \"Users\" SET \"RoleId\" = 1 WHERE \"RoleId\" IS NULL OR \"RoleId\" = 0;");

            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "Users",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            // Backfill SearchText tạm thời cho legacy rows; CLI --task backfill (C# IdentityBackfill)
            // là nguồn chuẩn xác duy nhất theo AccountNormalization.BuildSearchText / SearchKey.From
            // (NFC + Trim + UpperInvariant) cho mọi dữ liệu, kể cả NFD và khoảng trắng tổ hợp.
            migrationBuilder.Sql("UPDATE \"Users\" SET \"SearchText\" = \"DisplayName\" || ' ' || \"Email\" WHERE \"SearchText\" = '';");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "Users",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            // Backfill UpdatedAt = CreatedAt cho user cũ để thỏa CHECK UpdatedAt >= CreatedAt.
            migrationBuilder.Sql("UPDATE \"Users\" SET \"UpdatedAt\" = \"CreatedAt\";");

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("UPDATE \"Users\" SET \"Version\" = 1 WHERE \"Version\" IS NULL OR \"Version\" < 1;");

            migrationBuilder.CreateTable(
                name: "EmailVerifications",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    TokenHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UsedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailVerifications", x => x.Id);
                    table.CheckConstraint("CK_EmailVerifications_ExpiresAt_After_CreatedAt", "\"ExpiresAt\" > \"CreatedAt\"");
                    table.CheckConstraint("CK_EmailVerifications_RevokedAt_Range", "\"RevokedAt\" IS NULL OR \"RevokedAt\" >= \"CreatedAt\"");
                    table.CheckConstraint("CK_EmailVerifications_TokenHash_Length", "length(\"TokenHash\") BETWEEN 1 AND 64");
                    table.CheckConstraint("CK_EmailVerifications_UsedAt_Range", "\"UsedAt\" IS NULL OR (\"UsedAt\" >= \"CreatedAt\" AND \"UsedAt\" < \"ExpiresAt\")");
                    table.CheckConstraint("CK_EmailVerifications_UsedAt_RevokedAt_MutuallyExclusive", "\"UsedAt\" IS NULL OR \"RevokedAt\" IS NULL");
                    table.ForeignKey(
                        name: "FK_EmailVerifications_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ExternalLogins",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    Provider = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Subject = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalLogins", x => x.Id);
                    table.CheckConstraint("CK_ExternalLogins_Provider_Length", "length(\"Provider\") BETWEEN 1 AND 50");
                    table.CheckConstraint("CK_ExternalLogins_Subject_Length", "length(\"Subject\") BETWEEN 1 AND 255");
                    table.ForeignKey(
                        name: "FK_ExternalLogins_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Roles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    Code = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    IsSystem = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Roles", x => x.Id);
                    table.CheckConstraint("CK_Roles_Code_Length", "length(\"Code\") BETWEEN 1 AND 20");
                    table.CheckConstraint("CK_Roles_Description_Length", "length(\"Description\") <= 200");
                    table.CheckConstraint("CK_Roles_IsSystem_Bool", "\"IsSystem\" IN (0, 1)");
                });

            // Thu hồi phiên cũ đúng một lần tại thời điểm chuyển đổi (D20/D24).
            migrationBuilder.Sql("DELETE FROM \"AuthSessions\";");

            migrationBuilder.InsertData(
                table: "Roles",
                columns: new[] { "Id", "Code", "Description", "IsSystem" },
                values: new object[,]
                {
                    { 1, "User", "Thành viên", true },
                    { 2, "Admin", "Quản trị viên", true }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_RoleId",
                table: "Users",
                column: "RoleId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Address_Length",
                table: "Users",
                sql: "\"Address\" IS NULL OR length(\"Address\") <= 255");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_BirthYear_Range",
                table: "Users",
                sql: "\"BirthYear\" IS NULL OR \"BirthYear\" >= 1900");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_DisplayName_Length",
                table: "Users",
                sql: "length(\"DisplayName\") BETWEEN 2 AND 80");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Email_Length",
                table: "Users",
                sql: "length(\"Email\") BETWEEN 1 AND 254");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_EmailConfirmed_Bool",
                table: "Users",
                sql: "\"EmailConfirmed\" IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_IsActive_Bool",
                table: "Users",
                sql: "\"IsActive\" IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_NormalizedEmail_Length",
                table: "Users",
                sql: "length(\"NormalizedEmail\") BETWEEN 1 AND 254");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_PhoneNumber_Length",
                table: "Users",
                sql: "\"PhoneNumber\" IS NULL OR length(\"PhoneNumber\") <= 20");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_UpdatedAt_After_CreatedAt",
                table: "Users",
                sql: "\"UpdatedAt\" >= \"CreatedAt\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Version_Positive",
                table: "Users",
                sql: "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AuthSessions_Id_Length",
                table: "AuthSessions",
                sql: "length(\"Id\") BETWEEN 1 AND 32");

            migrationBuilder.CreateIndex(
                name: "IX_EmailVerifications_ExpiresAt",
                table: "EmailVerifications",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_EmailVerifications_TokenHash",
                table: "EmailVerifications",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmailVerifications_UserId",
                table: "EmailVerifications",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalLogins_Provider_Subject",
                table: "ExternalLogins",
                columns: new[] { "Provider", "Subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalLogins_UserId_Provider",
                table: "ExternalLogins",
                columns: new[] { "UserId", "Provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Roles_Code",
                table: "Roles",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Roles_RoleId",
                table: "Users",
                column: "RoleId",
                principalTable: "Roles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Roles_RoleId",
                table: "Users");

            migrationBuilder.DropTable(
                name: "EmailVerifications");

            migrationBuilder.DropTable(
                name: "ExternalLogins");

            migrationBuilder.DropTable(
                name: "Roles");

            migrationBuilder.DropIndex(
                name: "IX_Users_RoleId",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Address_Length",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_BirthYear_Range",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_DisplayName_Length",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Email_Length",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_EmailConfirmed_Bool",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_IsActive_Bool",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_NormalizedEmail_Length",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_PhoneNumber_Length",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_UpdatedAt_After_CreatedAt",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Version_Positive",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AuthSessions_Id_Length",
                table: "AuthSessions");

            migrationBuilder.DropColumn(
                name: "Address",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "BirthYear",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "EmailConfirmed",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "PhoneNumber",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RoleId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Users");

            migrationBuilder.AlterColumn<string>(
                name: "PasswordHash",
                table: "Users",
                type: "TEXT",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldNullable: true);
        }
    }
}
