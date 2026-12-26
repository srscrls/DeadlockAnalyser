using System.Windows;

namespace DeadlockAnalyser.Shared.Dialogs;

public interface IFilePicker
{
    string[] ChooseDeadlocks(Window owner);
    string? ChooseSql(Window owner);
}
