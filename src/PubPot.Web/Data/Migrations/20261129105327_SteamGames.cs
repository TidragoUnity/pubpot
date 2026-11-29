using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PubPot.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SteamGames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "steam_games",
                columns: table => new
                {
                    app_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    short_description_de = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    short_description_en = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    genres_de = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    genres_en = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    developers = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    publishers = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    release_date = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    coming_soon = table.Column<bool>(type: "boolean", nullable: false),
                    is_free = table.Column<bool>(type: "boolean", nullable: false),
                    price_cents = table.Column<int>(type: "integer", nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    recommendations = table.Column<int>(type: "integer", nullable: true),
                    website = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    twitch_category_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    twitch_category_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_steam_games", x => x.app_id);
                });

            migrationBuilder.CreateTable(
                name: "steam_game_images",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    app_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    content_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    data = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_steam_game_images", x => x.id);
                    table.ForeignKey(
                        name: "fk_steam_game_images_steam_games_app_id",
                        column: x => x.app_id,
                        principalTable: "steam_games",
                        principalColumn: "app_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_steam_game_images_app_id_kind_position",
                table: "steam_game_images",
                columns: new[] { "app_id", "kind", "position" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "steam_game_images");

            migrationBuilder.DropTable(
                name: "steam_games");
        }
    }
}
