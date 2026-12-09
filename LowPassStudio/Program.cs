using System.Globalization;
using System.Windows.Forms;

namespace LowPassStudio;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // 數字格式統一使用英文小數點（例如 0.05859），避免不同地區設定造成顯示不一致
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
