using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeviceSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    installation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    device_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    platform = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    app_version = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_sessions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_user_sessions_user_id_installation_id",
                table: "user_sessions",
                columns: new[] { "user_id", "installation_id" },
                unique: true,
                filter: "revoked_at IS NULL AND installation_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_user_sessions_user_id_revoked_at",
                table: "user_sessions",
                columns: new[] { "user_id", "revoked_at" });

            // Every existing refresh-token family becomes a session, so users signed in before this release stay signed in.
            // Families with no usable token are recorded as ended. Device names are unknown for them.
            migrationBuilder.Sql("""
                INSERT INTO user_sessions (id, user_id, client, installation_id, device_name, platform, app_version, created_at, last_seen_at,
                                           last_ip, expires_at, revoked_at, revoked_reason)
                SELECT f.family_id, f.user_id, 'Web', NULL, 'Earlier sign-in', NULL, NULL, f.created_at, f.last_seen_at,
                       f.last_ip, GREATEST(f.max_expires, f.created_at + interval '30 days'),
                       CASE WHEN f.active THEN NULL ELSE COALESCE(f.last_revoked, now()) END,
                       CASE WHEN f.active THEN NULL ELSE 'ended before upgrade' END
                FROM (
                    SELECT t.family_id, MIN(t.user_id::text)::uuid AS user_id, MIN(t.created_at) AS created_at, MAX(t.created_at) AS last_seen_at,
                           (ARRAY_AGG(t.created_by_ip ORDER BY t.created_at DESC))[1] AS last_ip, MAX(t.expires_at) AS max_expires,
                           MAX(t.revoked_at) AS last_revoked, BOOL_OR(t.revoked_at IS NULL AND t.expires_at > now()) AS active
                    FROM refresh_tokens t GROUP BY t.family_id
                ) f;
                """);

            migrationBuilder.AddForeignKey(
                name: "fk_refresh_tokens_user_sessions_family_id",
                table: "refresh_tokens",
                column: "family_id",
                principalTable: "user_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_refresh_tokens_user_sessions_family_id",
                table: "refresh_tokens");

            migrationBuilder.DropTable(
                name: "user_sessions");
        }
    }
}
