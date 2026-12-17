using System.Windows;

namespace GumballZ.IPhoneFF;

public partial class App : Application
{
    static App() => IPhoneMirror.SharedUI.Services.WpfLayoutCompatibility.Enable();
}
