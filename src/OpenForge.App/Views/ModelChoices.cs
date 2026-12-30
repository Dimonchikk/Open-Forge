// Open Forge — меню вибору моделі для «Чату» й «Коду»: встановлені моделі з коротким описом, а внизу —
// «Завантажити інші моделі…» (або «Встановити Ollama…», якщо її ще немає). Окремого розділу для моделей у меню програми немає.
using System.Globalization;
using OpenForge.App.Controls;
using OpenForge.App.Shell;
using OpenForge.Core.Catalog;

namespace OpenForge.App.Views;

public static class ModelChoices
{
    /// <summary>Назва для людей: з каталогу, інакше — як її знає Ollama.</summary>
    public static string NameOf(string? model) =>
        string.IsNullOrEmpty(model) ? "Обрати модель" : ModelCatalog.Find(model)?.Name ?? model;

    public static IEnumerable<Choice> For(ShellViewModel shell, string? current, Action<string> pick)
    {
        foreach (string m in shell.Chat.Models)
        {
            string id = m;
            string detail = (string)ModelInfoConverter.Instance.Convert(m, typeof(string), "detail", CultureInfo.CurrentUICulture);
            yield return new Choice(NameOf(m), detail, m == current, () => pick(id));
        }
        if (!shell.OllamaInstalled && !shell.OllamaRunning)
            yield return new Choice("Встановити Ollama…", "Безкоштовна програма, що запускає моделі на твоєму ПК", false, () => shell.InstallOllamaCommand.Execute(null)) { Icon = "Download", Separated = true };
        else if (!shell.OllamaRunning)
            yield return new Choice("Запустити Ollama", "Без неї моделі не відповідають", false, () => shell.StartOllamaCommand.Execute(null)) { Icon = "Play", Separated = true };
        yield return new Choice("Завантажити інші моделі…", "", false, () => shell.Page = Page.Models) { Icon = "Plus", Separated = shell.OllamaRunning };
    }
}
