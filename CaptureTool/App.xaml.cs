using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace CaptureTool
{
    /// <summary>
    /// App.xaml の相互作用ロジック
    /// </summary>
    public partial class App : Application
    {
        private void Application_SessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            Shutdown();
        }

        private void Application_Startup(object sender, StartupEventArgs e)
        {
#if DEBUG
            // 対象例外を握りつぶさない。診断出力はデバッガ接続時のみ。
            if (Debugger.IsAttached)
                AppDomain.CurrentDomain.FirstChanceException += OnFirstChanceException;
#endif
        }

#if DEBUG
        private static readonly HashSet<string> ReportedMissingMethods = new HashSet<string>();
        private static void OnFirstChanceException(object sender,
            System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
        {
            var missing = e.Exception as MissingMethodException;
            if (missing == null) return;
            try
            {
                string detail = missing.ToString();
                lock (ReportedMissingMethods)
                {
                    if (ReportedMissingMethods.Count >= 8 || !ReportedMissingMethods.Add(detail))
                        return;
                }
                Debug.WriteLine("=== MissingMethodException 診断（処理済みの例外も含む）===");
                Debug.WriteLine(detail);
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string name = assembly.GetName().Name;
                    if (name == "ClosedXML" || name == "DocumentFormat.OpenXml" ||
                        name == "ExcelNumberFormat" || name == "System.IO.Packaging")
                    {
                        Debug.WriteLine("読込済みアセンブリ: " + assembly.FullName);
                        if (!assembly.IsDynamic) Debug.WriteLine("場所: " + assembly.Location);
                    }
                }
                Debug.WriteLine("=== 診断終わり ===");
            }
            catch (Exception)
            {
                // 診断失敗が元の例外処理へ影響しないようにする。
            }
        }
#endif
    }
}
