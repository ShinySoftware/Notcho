using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;
using Notcho.Views;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho;

/// <summary>Settings' Post category: the people a post can mention, and who they are on each network.</summary>
public sealed partial class SettingsPage
{
    // Kept across rebuilds, like the other boxes: who's being changed (null while adding), what the form last
    // held, and why the person couldn't be saved.
    static string? postEditing;
    static PostPerson postBoxes = Empty();
    static string? postError;

    /// <summary>The next Settings page opens on Post: from the Post tab's People button.</summary>
    internal static void StartOnPost() => category = SettingsCategory.Post;

}
