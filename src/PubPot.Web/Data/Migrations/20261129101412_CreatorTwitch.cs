using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PubPot.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class CreatorTwitch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "twitch_login",
                table: "signups",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "twitch_user_id",
                table: "signups",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "twitch_verified_at",
                table: "signups",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_signups_twitch_user_id",
                table: "signups",
                column: "twitch_user_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_signups_twitch_user_id",
                table: "signups");

            migrationBuilder.DropColumn(
                name: "twitch_login",
                table: "signups");

            migrationBuilder.DropColumn(
                name: "twitch_user_id",
                table: "signups");

            migrationBuilder.DropColumn(
                name: "twitch_verified_at",
                table: "signups");
        }
    }
}
