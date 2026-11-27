using Scm.Cli;
using Spectre.Console;
using Spectre.Console.Cli;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
var app = new CommandApp();
app.Configure(config =>
{
    config.SetApplicationName("scm");
    config.AddCommand<SetupCommand>("setup").WithDescription("Установити сервер і підготувати комплект учнівського ПК.");
    config.AddCommand<JoinCommand>("join").WithDescription("Приєднати цей учнівський ПК до домену й установити агент.");
    config.SetExceptionHandler((exception, _) =>
    {
        AnsiConsole.MarkupLine("[red]" + Markup.Escape(exception.Message) + "[/]");
        return 1;
    });
});
return app.Run(args);
