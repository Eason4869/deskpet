using System;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
namespace Dafeiyu.Tests
{
    public static class LocalizationUiTests
    {
        static int checks;
        static void Check(bool value,string name){if(!value)throw new Exception(name);checks++;}
        static void CheckAuthorizationQuota()
        {
            var reset=new DateTimeOffset(2026,12,4,10,0,0,TimeSpan.Zero);
            var row=AuthorizationCenterPanel.QuotaRow(new AuthorizationUsageRow { Label="Quota allowance",RemainingPercent=0,ResetsAt=reset });
            var detail=(TextBlock)row.Children[0];
            var progress=(ProgressBar)row.Children[1];
            row.Measure(new Size(220,Double.PositiveInfinity));
            row.Arrange(new Rect(0,0,220,row.DesiredSize.Height));
            Check(progress.Value==0&&detail.Text.Contains(0d.ToString("P0",CultureInfo.CurrentCulture)),"zero quota has a zero-valued bar and percentage text");
            Check(detail.Text.Contains(reset.ToLocalTime().ToString("g",CultureInfo.CurrentCulture)),"quota row includes the localized reset date");
            Check(Grid.GetColumn(progress)==1&&progress.ActualWidth>0&&progress.TranslatePoint(new Point(),row).X>=detail.ActualWidth&&
                AutomationProperties.GetLabeledBy(progress)==detail,"quota detail wraps on the left and labels the progress bar on the right");
            var missing=AuthorizationCenterPanel.QuotaRow(new AuthorizationUsageRow { Label="Quota allowance" });
            Check(missing.Children.Count==1&&((TextBlock)missing.Children[0]).Text=="Quota allowance","unknown quota has neither a bar nor a percentage");
        }
        [STAThread]public static int Main()
        {
            try
            {
                var choices=ImageGenerationSettings.DefaultChoices(new[]{"1024x1024"});
                choices.SelectedIndex=0;
                Check(ImageGenerationSettings.Optional(choices)=="","default option omits parameter");
                choices.ItemsSource=new[]{"A different display label","1024x1024"};choices.SelectedIndex=0;
                Check(ImageGenerationSettings.Optional(choices)=="","default identity independent of display text");
                choices.SelectedIndex=1;
                Check(ImageGenerationSettings.Optional(choices)=="1024x1024","custom choice retained");
                var method=typeof(ConversationSession).GetMethod("PreviewSpeechAsync");
                Check(method.ReturnType==typeof(System.Threading.Tasks.Task<bool>),"speech preview exposes success result instead of notice comparison");
                Check(typeof(ConversationRenameDialog).GetConstructors()[0].GetParameters().Length==4,"rename dialog has explicit section purpose");
                CheckAuthorizationQuota();
                using(var pane=new BrowserPane())
                {
                    var flags=BindingFlags.Instance|BindingFlags.NonPublic;
                    Action<string,object[]> invoke=(name,args)=>typeof(BrowserPane).GetMethod(name,flags).Invoke(pane,args);
                    invoke("OnDownloadNotice",new object[]{"Translated download rejection"});
                    invoke("ShowError",new object[]{new System.IO.IOException("fixture"),0});
                    var notice=(TextBlock)typeof(BrowserPane).GetField("notice",flags).GetValue(pane);
                    Check(notice.Text=="Translated download rejection","download refusal takes precedence independent of wording");
                    invoke("OnStarted",new object[]{System.Threading.Tasks.Task.FromException(new System.IO.IOException("fixture")),"https://fixture.invalid/next"});
                    pane.Ready.GetAwaiter().GetResult();
                    Check(notice.Text=="网页未能打开，请检查网址、网络和 WebView2 运行时。","a subsequent page error clears previous download priority");
                }
                Console.WriteLine("LocalizationUiTests: "+checks+" passed");return 0;
            }
            catch(Exception e){Console.Error.WriteLine("FAIL LocalizationUiTests: "+e);return 1;}
        }
    }
}
