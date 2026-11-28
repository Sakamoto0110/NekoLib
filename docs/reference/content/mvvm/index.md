# NekoLib.Mvvm for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Mvvm target in the HTML reference

`NekoLib.Mvvm` is a deliberately small, dependency-free binding-helper package. It provides [ViewModelBase](xref:NekoLib.Mvvm.ViewModelBase), [RelayCommand](xref:NekoLib.Mvvm.RelayCommand) and `RelayCommand<T>` for applications that use `INotifyPropertyChanged` and `ICommand`, including WinForms and WPF.

## Bind a property and a command

<!-- targets: net481 -->
This console example uses top-level statements. For .NET Framework 4.8.1, set `<LangVersion>9.0</LangVersion>` or later in the project file.
<!-- /targets -->

```csharp
using System;
using NekoLib.Mvvm;

var order = new OrderViewModel(Console.WriteLine);
order.Save.CanExecuteChanged += (_, __) => Console.WriteLine(order.Save.CanExecute(null));
order.Customer = "Mochi"; // Prints True.
order.Save.Execute(null); // Prints Mochi.

public sealed class OrderViewModel : ViewModelBase
{
    private string? _customer;

    public string? Customer
    {
        get => _customer;
        set
        {
            if (SetProperty(ref _customer, value))
                Save.RaiseCanExecuteChanged();
        }
    }

    public RelayCommand Save { get; }

    public OrderViewModel(Action<string> saveCustomer)
    {
        Save = new RelayCommand(() => saveCustomer(_customer!), () => !string.IsNullOrEmpty(_customer));
    }
}
```

A bound button listens for `CanExecuteChanged`. Raise it when `SetProperty` reports a change to a value used by the command predicate.

## Read next

- [Mvvm technical reference](../../../modules/Mvvm/REFERENCE.md)
- [ViewModelBase](xref:NekoLib.Mvvm.ViewModelBase)
- [RelayCommand](xref:NekoLib.Mvvm.RelayCommand)
