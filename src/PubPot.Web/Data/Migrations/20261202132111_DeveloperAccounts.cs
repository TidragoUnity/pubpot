using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PubPot.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeveloperAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "developer_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    steam_id = table.Column<string>(type: "character varying(17)", maxLength: 17, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    email_confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    language = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_activity_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    retention_warning_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_developer_accounts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "developer_email_confirmations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_developer_email_confirmations", x => x.id);
                    table.ForeignKey(
                        name: "fk_developer_email_confirmations_developer_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "developer_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_developer_accounts_last_activity_at",
                table: "developer_accounts",
                column: "last_activity_at");

            migrationBuilder.CreateIndex(
                name: "ix_developer_accounts_retention_warning_sent_at",
                table: "developer_accounts",
                column: "retention_warning_sent_at");

            migrationBuilder.CreateIndex(
                name: "ix_developer_accounts_steam_id",
                table: "developer_accounts",
                column: "steam_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_developer_email_confirmations_account_id",
                table: "developer_email_confirmations",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_developer_email_confirmations_token_hash",
                table: "developer_email_confirmations",
                column: "token_hash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "developer_email_confirmations");

            migrationBuilder.DropTable(
                name: "developer_accounts");
        }
    }
}
