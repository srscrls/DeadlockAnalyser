using System.Windows;
using Microsoft.Win32;

namespace DeadlockAnalyser.Shared.Dialogs;

internal sealed class FilePicker : IFilePicker
{
    public string[] ChooseDeadlocks(Window owner)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = "SQL Server deadlock files|*.xdl;*.xml" };
        return dialog.ShowDialog(owner) == true ? dialog.FileNames : [];
    }

    public string? ChooseSql(Window owner)
    {
        var dialog = new OpenFileDialog { Filter = "SQL and text files|*.sql;*.txt|All files|*.*" };
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }
}
