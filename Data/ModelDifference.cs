using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace SmartNutrition.Data;

// Local comparison of the EF snapshot and the current model. It does not open a connection.
public static class ModelDifference
{
    public static IReadOnlyList<string> Describe()
    {
        using var context = new ApplicationDbContextFactory().CreateDbContext([]);
        var differ = context.GetService<IMigrationsModelDiffer>();
        var initializer = context.GetService<IModelRuntimeInitializer>();
        var current = context.GetService<IDesignTimeModel>().Model.GetRelationalModel();
        var snapshot = initializer
            .Initialize(new Migrations.ApplicationDbContextModelSnapshot().Model)
            .GetRelationalModel();
        return differ.GetDifferences(snapshot, current).Select(DescribeOperation).ToList();
    }

    private static string DescribeOperation(MigrationOperation operation) => operation switch
    {
        AddColumnOperation column => $"AddColumn {column.Table}.{column.Name} nullable={column.IsNullable}",
        DropColumnOperation column => $"DropColumn {column.Table}.{column.Name}",
        AlterColumnOperation column => $"AlterColumn {column.Table}.{column.Name} nullable={column.IsNullable} type={column.ColumnType}",
        AddForeignKeyOperation key => $"AddForeignKey {key.Table} ({string.Join(",", key.Columns)}) onDelete={key.OnDelete}",
        DropForeignKeyOperation key => $"DropForeignKey {key.Table} {key.Name}",
        CreateIndexOperation index => $"CreateIndex {index.Table} {index.Name}",
        DropIndexOperation index => $"DropIndex {index.Table} {index.Name}",
        _ => operation.GetType().Name + " " + operation
    };
}
