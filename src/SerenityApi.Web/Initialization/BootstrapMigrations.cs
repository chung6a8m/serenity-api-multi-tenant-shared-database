using FluentMigrator.Runner;
using SerenityApi.Migrations.DefaultDB;

namespace SerenityApi.Initialization;

public static class BootstrapMigrations
{
    public static void Apply(IServiceProvider services) => Apply(services, targetVersion: null);

    internal static void Apply(IServiceProvider services, long? targetVersion)
    {
        var connection = services.GetRequiredService<ISqlConnections>().TryGetConnectionString("Default");
        if (connection?.ProviderName != "Microsoft.Data.SqlClient" || string.IsNullOrWhiteSpace(connection.ConnectionString))
            throw new InvalidOperationException("Configure ConnectionStrings:Default for the SQL Server database before migrating.");

        var userEntityOptions = services.GetRequiredService<IOptions<UserEntityOptions>>();
        using var migrationServices = new ServiceCollection()
            .AddLogging()
            .AddFluentMigratorCore()
            .ConfigureRunner(runner => runner.AddSqlServer()
                .WithGlobalConnectionString(connection.ConnectionString)
                .ScanIn(typeof(DefaultDB_20141103_1400_Initial).Assembly).For.Migrations())
            .Configure<FluentMigrator.Runner.Initialization.RunnerOptions>(options =>
            {
                var defaultTag = TargetDBAttribute.GetTag("Default");
                options.Tags = targetVersion == DefaultDB_20261206_1500_WarehouseTenantCutover.Version
                    ? [DefaultDB_20261206_1500_WarehouseTenantCutover.Tag]
                    : [defaultTag];
            })
            .Configure<UserEntityOptions>(options => options.AssignFrom(userEntityOptions))
            .BuildServiceProvider();

        using var scope = migrationServices.CreateScope();
        var runner = scope.ServiceProvider.GetRequiredService<IMigrationRunner>();
        if (targetVersion is { } version)
            runner.MigrateUp(version);
        else
            runner.MigrateUp();
    }
}
