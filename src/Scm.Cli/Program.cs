using Scm.Cli;
using Spectre.Console;
using Spectre.Console.Cli;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
var app = new CommandApp();
app.Configure(config =>
{
    config.SetApplicationName("scm");
#if !SCM_WORKSTATION
    config.AddCommand<SetupCommand>("setup").WithDescription("Установити сервер і підготувати комплект учнівського ПК.");
#endif
#if SCM_WINDOWS
    config.AddCommand<JoinCommand>("join").WithDescription("Приєднати цей учнівський ПК з Windows до домену й установити агент.");
#endif
    config.SetExceptionHandler((exception, _) =>
    {
        AnsiConsole.MarkupLine("[red]" + Markup.Escape(exception.Message) + "[/]");
        return 1;
    });
});
#if SCM_WINDOWS
if (args.Length == 0 && File.Exists(Path.Combine(AppContext.BaseDirectory, "school.json")))
{
    var result = app.Run(["join", "--kit", AppContext.BaseDirectory]);
    if (!Console.IsInputRedirected)
    {
        AnsiConsole.WriteLine("Натисніть Enter, щоб закрити вікно.");
        Console.ReadLine();
    }
    return result;
}
#endif
return app.Run(args);
