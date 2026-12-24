using System.Windows;
using Microsoft.Win32;

namespace D365SSRSTool;

/// <summary>Asks for the file of a picture to embed: a new image's, or one put in an image of the design.</summary>
internal static class PictureDialog
{
    public static string? Ask(Window owner)
    {
        var dialog = new OpenFileDialog { Title = "A picture to embed in the report", Filter = "Pictures (*.png;*.jpg;*.jpeg;*.gif;*.bmp)|*.png;*.jpg;*.jpeg;*.gif;*.bmp|All files|*.*" };
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }
}
