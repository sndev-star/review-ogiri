using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReviewOgiri.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTopicPublication : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPublished",
                table: "Topics",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("UPDATE \"Topics\" SET \"IsPublished\" = TRUE WHERE \"DeletedAt\" IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsPublished",
                table: "Topics");
        }
    }
}
