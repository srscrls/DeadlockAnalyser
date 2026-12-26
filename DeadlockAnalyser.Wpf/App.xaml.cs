using System.Windows;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Infrastructure.FileSystem;
using DeadlockAnalyser.Infrastructure.Xml;
using DeadlockAnalyser.Infrastructure.SqlServer.Connections;
using DeadlockAnalyser.Infrastructure.SqlServer.Database;
using DeadlockAnalyser.Infrastructure.SqlServer.Definitions;
using DeadlockAnalyser.Infrastructure.SqlServer.ExtendedEvents;
using DeadlockAnalyser.Infrastructure.SqlServer.Resources;
using DeadlockAnalyser.Overview;
using DeadlockAnalyser.Shared.Dialogs;
using DeadlockAnalyser.Shell;
using DeadlockAnalyser.ViewModels.Shell;
using DeadlockAnalyser.ViewModels.Overview;
using Microsoft.Extensions.DependencyInjection;

namespace DeadlockAnalyser;

public partial class App : Application
{
    private ServiceProvider? services;

    public static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ISqlConnectionFactory, SqlConnectionFactory>();
        services.AddSingleton<ISqlDefinitionReader, SqlDefinitionReader>();
        services.AddSingleton<ISqlDependencyReader, SqlDependencyReader>();
        services.AddSingleton<IKeyRecordReader, KeyRecordReader>();
        services.AddSingleton<IPageReader, PageReader>();
        services.AddSingleton<IExtendedEventsReader, ExtendedEventsReader>();
        services.AddSingleton<IDatabaseCatalog, DatabaseCatalog>();
        services.AddSingleton<IDatabaseMappingValidator, DatabaseMappingValidator>();
        services.AddSingleton<IDeadlockXmlReader, DeadlockXmlReader>();
        services.AddSingleton<IDeadlockFileReader, DeadlockFileReader>();
        services.AddSingleton<ISqlFileReader, SqlFileReader>();
        services.AddSingleton<IFilePicker, FilePicker>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddTransient<OverviewResolutionViewModel>();
        services.AddTransient<KeyLookup>();
        services.AddTransient<ProcedureLookup>();
        services.AddTransient<LockOverview>();
        services.AddTransient<ShellViewModel>();
        services.AddTransient<MainWindow>();
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        services = CreateServices();
        MainWindow = services.GetRequiredService<MainWindow>();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        services?.Dispose();
        base.OnExit(e);
    }
}
