using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PubPot.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class CatalogTestCreators : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "catalog_test_creators",
                columns: table => new
                {
                    app_id = table.Column<long>(type: "bigint", nullable: false),
                    twitch_user_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    twitch_login = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_catalog_test_creators", x => new { x.app_id, x.twitch_user_id });
                    table.ForeignKey(
                        name: "fk_catalog_test_creators_steam_games_app_id",
                        column: x => x.app_id,
                        principalTable: "steam_games",
                        principalColumn: "app_id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "catalog_test_creators");
        }
    }
}
