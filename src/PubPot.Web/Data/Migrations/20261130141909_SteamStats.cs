using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PubPot.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SteamStats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "steam_player_samples",
                columns: table => new
                {
                    app_id = table.Column<long>(type: "bigint", nullable: false),
                    taken_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    players = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_steam_player_samples", x => new { x.app_id, x.taken_at });
                    table.ForeignKey(
                        name: "fk_steam_player_samples_steam_games_app_id",
                        column: x => x.app_id,
                        principalTable: "steam_games",
                        principalColumn: "app_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "steam_review_counts",
                columns: table => new
                {
                    app_id = table.Column<long>(type: "bigint", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    total = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_steam_review_counts", x => new { x.app_id, x.day });
                    table.ForeignKey(
                        name: "fk_steam_review_counts_steam_games_app_id",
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
                name: "steam_player_samples");

            migrationBuilder.DropTable(
                name: "steam_review_counts");
        }
    }
}
