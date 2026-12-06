using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OxyKit.Flow.Infrastructure;

#nullable disable

namespace OxyKit.Flow.Infrastructure.Postgres.Migrations;

[DbContext(typeof(FlowDbContext))]
[Migration("20261204143000_AddJobCompositeIndexes")]
public partial class AddJobCompositeIndexes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_Jobs_Status_CreatedAt",
            table: "Jobs",
            columns: new[] { "Status", "CreatedAt" }
        );

        migrationBuilder.CreateIndex(
            name: "IX_Jobs_Status_ProcessingStartedAt",
            table: "Jobs",
            columns: new[] { "Status", "ProcessingStartedAt" }
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_Jobs_Status_ProcessingStartedAt", table: "Jobs");
        migrationBuilder.DropIndex(name: "IX_Jobs_Status_CreatedAt", table: "Jobs");
    }
}
