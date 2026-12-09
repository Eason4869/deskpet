using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Dafeiyu.Tests
{
    public static class ImageGenerationUiTests
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct PointerPosition{public int X,Y;}
        [System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)]static extern bool SetCursorPos(int x,int y);
        [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool GetCursorPos(out PointerPosition point);
        [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr WindowFromPoint(PointerPosition point);
        [System.Runtime.InteropServices.DllImport("user32.dll")]static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
        static Application app;static PetWindow pet;static int checks;static string root;
        static void Check(bool value,string name){if(!value)throw new Exception("FAIL "+name);checks++;Console.WriteLine("PASS "+name);}
        static IEnumerable<T> All<T>(DependencyObject p)where T:DependencyObject{if(p is T)yield return(T)p;for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++)foreach(var t in All<T>(VisualTreeHelper.GetChild(p,i)))yield return t;}
        static Button Button(DependencyObject p,string id){return All<Button>(p).Single(b=>b.Name==id);}static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));}
        static IEnumerable<MenuItem> MenuItems(ItemsControl menu){foreach(MenuItem item in menu.Items.OfType<MenuItem>()){yield return item;foreach(var child in MenuItems(item))yield return child;}}
        static MenuItem Menu(ImageWorkspacePage page,string name){return MenuItems(Button(page,"ImageGalleryFilter").ContextMenu).Single(m=>m.Name==name);}
        static async Task ChooseMenu(ImageWorkspacePage page,string name,string value=null){Click(Button(page,"ImageGalleryFilter"));await Task.Delay(20);var item=MenuItems(Button(page,"ImageGalleryFilter").ContextMenu).Single(m=>m.Name==name&&(value==null||m.Header as string==value));var chain=new List<MenuItem>();for(var parent=ItemsControl.ItemsControlFromItemContainer(item) as MenuItem;parent!=null;parent=ItemsControl.ItemsControlFromItemContainer(parent) as MenuItem)chain.Insert(0,parent);foreach(var parent in chain){parent.IsSubmenuOpen=true;await Task.Delay(20);}typeof(MenuItem).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(item,null);Button(page,"ImageGalleryFilter").ContextMenu.IsOpen=false;await Task.Delay(30);}
        static async Task Layout(ImageWorkspacePage page,int index){var dropdown=All<ComboBox>(page).Single(c=>c.Name=="GalleryLayout");dropdown.IsDropDownOpen=true;await Task.Delay(20);dropdown.SelectedIndex=index;dropdown.IsDropDownOpen=false;await Task.Delay(50);}
        static void Capture(Window window,string name){window.UpdateLayout();var bitmap=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(Path.Combine(root,name)))encoder.Save(file);}
        static void GenerationFailure(Window host,ImageWorkspacePage page,string reason)
        {
            var scroll=All<ScrollViewer>(page).Single(v=>v.Name=="ImageGenerationScroll");
            var lines=new List<string>{reason,"WorkArea="+SystemParameters.WorkArea,"Host="+host.ActualWidth+"x"+host.ActualHeight,"Page="+page.ActualWidth+"x"+page.ActualHeight,"Scroll viewport="+scroll.ViewportWidth+"x"+scroll.ViewportHeight+" extent="+scroll.ExtentWidth+"x"+scroll.ExtentHeight+" offset="+scroll.HorizontalOffset+","+scroll.VerticalOffset};
            foreach(var element in All<FrameworkElement>(page).Where(e=>new[]{"ImageGenerationLayout","ImageGenerationParameters","ImageGenerationPreview","ImagePromptComposer","WorkspaceGeneratedImage","StartImageGeneration","ImageReferenceUpload"}.Contains(e.Name)))lines.Add(element.Name+" bounds="+new Rect(element.TranslatePoint(new Point(),page),element.RenderSize)+" desired="+element.DesiredSize);
            foreach(var image in All<Image>(page).Where(i=>i.Name=="WorkspaceGeneratedImage")){var bitmap=image.Source as BitmapSource;lines.Add(image.Name+" loaded="+image.IsLoaded+" visible="+image.IsVisible+" measureValid="+image.IsMeasureValid+" arrangeValid="+image.IsArrangeValid+" source="+(bitmap==null?"none":bitmap.PixelWidth+"x"+bitmap.PixelHeight));}
            string detail=String.Join(Environment.NewLine,lines);Console.Error.WriteLine(detail);File.WriteAllText(Path.Combine(root,"generation-layout-failure.txt"),detail);Capture(host,"generation-layout-failure.png");
        }
        static Rect Bounds(FrameworkElement element,UIElement relative){return new Rect(element.TranslatePoint(new Point(),relative),element.RenderSize);}
        static bool Fits(Rect viewport,Rect bounds){viewport.Inflate(1,1);return viewport.Contains(bounds);}
        static async Task SettleLayout(Window host){host.UpdateLayout();await host.Dispatcher.InvokeAsync(new Action(host.UpdateLayout),System.Windows.Threading.DispatcherPriority.Normal).Task;}
        static async Task<Image> WaitForWorkspacePreview(Window host,ImageWorkspacePage page)
        {
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            while(elapsed.ElapsedMilliseconds<5000)
            {
                var preview=All<WorkspaceImagePreview>(page).SingleOrDefault();
                var image=preview==null?null:All<Image>(preview).SingleOrDefault();
                var bitmap=image==null?null:image.Source as BitmapSource;
                // Replacement runs from Loaded/dispatcher callbacks; existence alone precedes layout.
                if(image!=null&&image.IsLoaded&&image.IsVisible&&image.IsMeasureValid&&image.IsArrangeValid&&bitmap!=null&&bitmap.PixelWidth>0&&bitmap.PixelHeight>0&&image.RenderSize.Width>0&&image.RenderSize.Height>0)return image;
                await Task.Delay(20);
            }
            const string reason="workspace preview did not become loaded, decoded and arranged within five seconds";
            GenerationFailure(host,page,reason);throw new Exception(reason);
        }
        static void GenerationCheck(bool value,Window host,ImageWorkspacePage page,string name){if(!value)GenerationFailure(host,page,name);Check(value,name);}
        static async Task CompletedGenerationLayoutChecks(ChatWindow chat,ImageWorkspacePage page)
        {
            double originalHeight=chat.Height;chat.Width=560;
            // Ui.Window bounds the initial host to the monitor work area. Short hosts deliberately scroll.
            foreach(double requestedHeight in new[]{originalHeight,692.0,560.0}.Distinct())
            {
                chat.Height=Math.Min(requestedHeight,SystemParameters.WorkArea.Height-36);await SettleLayout(chat);
                var scroll=All<ScrollViewer>(page).Single(v=>v.Name=="ImageGenerationScroll");scroll.ScrollToTop();await SettleLayout(chat);
                var composer=All<Border>(page).Single(b=>b.Name=="ImagePromptComposer");var preview=All<Image>(All<WorkspaceImagePreview>(page).Single()).Single();
                var viewport=new Rect(scroll.TranslatePoint(new Point(),page),new Size(scroll.ViewportWidth,scroll.ViewportHeight));var composerBounds=Bounds(composer,page);var previewBounds=Bounds(preview,page);
                string fixture="narrow completed host "+chat.ActualWidth+"x"+chat.ActualHeight;
                Console.WriteLine(fixture+" viewport="+viewport.Size+" extent="+scroll.ExtentWidth+","+scroll.ExtentHeight+" scrollable="+scroll.ScrollableHeight);
                GenerationCheck(composerBounds.Left>=viewport.Left-1&&composerBounds.Right<=viewport.Right+1&&previewBounds.Left>=viewport.Left-1&&previewBounds.Right<=viewport.Right+1&&preview.ActualWidth>200,chat,page,fixture+" keeps large preview and composer within horizontal viewport");
                if(chat.ActualHeight>=800)GenerationCheck(scroll.ScrollableHeight<=1&&Fits(viewport,composerBounds)&&Fits(viewport,previewBounds),chat,page,fixture+" fits complete preview and composer without scrolling");
                if(requestedHeight==560)GenerationCheck(scroll.ScrollableHeight>1,chat,page,fixture+" exposes vertical scrolling for full size result and composer");
                preview.BringIntoView();await SettleLayout(chat);GenerationCheck(Fits(viewport,Bounds(preview,page)),chat,page,fixture+" scroll reaches complete preview");
                Capture(chat,"generation-result-narrow-preview-"+(int)chat.ActualHeight+".png");
                composer.BringIntoView();await SettleLayout(chat);GenerationCheck(Fits(viewport,Bounds(composer,page))&&Fits(viewport,Bounds(Button(page,"StartImageGeneration"),page))&&Fits(viewport,Bounds(Button(page,"ImageReferenceUpload"),page)),chat,page,fixture+" scroll reaches complete composer and generation/reference actions");
                Capture(chat,"generation-result-narrow-"+(int)chat.ActualHeight+".png");
                if(requestedHeight==originalHeight)Capture(chat,"generation-result-narrow.png");
            }
            chat.Height=originalHeight;await SettleLayout(chat);
        }
        static async Task CaptureGallery(ChatWindow chat,ImageWorkspacePage page,string name){await Task.Delay(30);for(int wait=0;wait<1000&&All<ImageGalleryTile>(page).Any(t=>All<Image>(t).Single().Source==null);wait++)await Task.Delay(10);Check(All<ImageGalleryTile>(page).All(t=>All<Image>(t).Single().Source!=null),"gallery capture waits for decoded images "+name);Capture(chat,name);}
        static string ArrowMetrics(FrameworkElement control,System.Windows.Shapes.Path standard)
        {
            var arrow=All<System.Windows.Shapes.Path>(control).Single(a=>a.Data!=null&&Math.Abs(a.Data.Bounds.Width-8)<.01&&Math.Abs(a.Data.Bounds.Height-4)<.01);var dpi=VisualTreeHelper.GetDpi(control);
            var standardControl=(FrameworkElement)standard.TemplatedParent;double standardRight=standardControl.ActualWidth-standard.TranslatePoint(new Point(standard.ActualWidth,0),standardControl).X;double standardCenter=standard.TranslatePoint(new Point(0,standard.ActualHeight/2),standardControl).Y;var styled=control as Control;
            double right=control.ActualWidth-arrow.TranslatePoint(new Point(arrow.ActualWidth,0),control).X,center=arrow.TranslatePoint(new Point(0,arrow.ActualHeight/2),control).Y;
            return control.Name+" dpi="+dpi.DpiScaleX+","+dpi.DpiScaleY+" bounds="+Bounds(control,Window.GetWindow(control))+" arrow="+Bounds(arrow,control)+" geometry="+arrow.Data.ToString(System.Globalization.CultureInfo.InvariantCulture)+" geometryMatch="+(arrow.Data.ToString(System.Globalization.CultureInfo.InvariantCulture)==standard.Data.ToString(System.Globalization.CultureInfo.InvariantCulture))+" stroke="+arrow.StrokeThickness+" margin="+arrow.Margin+" right="+right+" rightDevicePixels="+(right*dpi.DpiScaleX)+" standardRight="+standardRight+" rightDelta="+(right-standardRight)+" font="+styled.FontFamily+" fontSize="+styled.FontSize+" center="+center+" expectedCenter="+control.ActualHeight/2+" centerDelta="+(center-control.ActualHeight/2)+" standardCenter="+standardCenter+" centerDeltaNative="+(center-standardCenter)+" color="+((SolidColorBrush)arrow.Stroke).Color+" standardColor="+((SolidColorBrush)standard.Stroke).Color;
        }
        static void ToolbarFailure(ChatWindow chat,ImageWorkspacePage page,string theme,System.Windows.Shapes.Path standard)
        {
            var source=PresentationSource.FromVisual(chat);string details="Theme="+theme+" rootDpi="+VisualTreeHelper.GetDpi(chat).DpiScaleX+","+VisualTreeHelper.GetDpi(chat).DpiScaleY+" composition="+(source==null?"none":source.CompositionTarget.TransformToDevice.ToString())+" host="+chat.ActualWidth+"x"+chat.ActualHeight+Environment.NewLine+String.Join(Environment.NewLine,new FrameworkElement[]{Button(page,"ImageGalleryFilter"),All<ComboBox>(page).Single(c=>c.Name=="GallerySort"),All<ComboBox>(page).Single(c=>c.Name=="GalleryLayout")}.Select(c=>ArrowMetrics(c,standard)));Console.Error.WriteLine(details);File.WriteAllText(Path.Combine(root,"gallery-toolbar-failure.txt"),details);Capture(chat,"gallery-toolbar-failure.png");
        }
        static void SetVisualDpi(ChatWindow chat,DpiScale dpi)
        {
            VisualTreeHelper.SetRootDpi(chat,dpi);
            // SetRootDpi changes visual DPI without the native WM_DPICHANGED invalidation.
            foreach(var element in All<FrameworkElement>(chat).ToArray()){element.InvalidateMeasure();element.InvalidateArrange();}
            chat.UpdateLayout();
        }
        static async Task ToolbarTextChecks(ChatWindow chat,ImageWorkspacePage page)
        {
            var originalDpi=VisualTreeHelper.GetDpi(chat);
            try{foreach(double scale in new[]{1.0,1.25,1.5}){SetVisualDpi(chat,new DpiScale(scale,scale));await SettleLayout(chat);var source=PresentationSource.FromVisual(chat);Console.WriteLine("Controlled toolbar visual DPI requested="+scale+" effective="+VisualTreeHelper.GetDpi(chat).DpiScaleX+" nativeComposition="+source.CompositionTarget.TransformToDevice);await ToolbarTextAtDpiChecks(chat,page);}}
            finally{SetVisualDpi(chat,originalDpi);}
        }
        static async Task ToolbarTextAtDpiChecks(ChatWindow chat,ImageWorkspacePage page)
        {
            foreach(string theme in new[]{"light","dark"})foreach(int width in new[]{1000,560})
            {
                ThemeManager.Apply(theme);chat.Width=width;await Task.Delay(40);
                var filter=Button(page,"ImageGalleryFilter");var filterArrow=All<System.Windows.Shapes.Path>(filter).SingleOrDefault(a=>a.Name=="ImageGalleryFilterArrow");Check(filterArrow!=null,"filter uses a vector dropdown arrow "+theme+" "+width);var filterLabel=All<TextBlock>(filter).Single(t=>t.Text=="筛选");var filterGlyphs=new FormattedText(filterLabel.Text,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface(filterLabel.FontFamily,filterLabel.FontStyle,filterLabel.FontWeight,filterLabel.FontStretch),filterLabel.FontSize,Ui.Ink,VisualTreeHelper.GetDpi(filterLabel).PixelsPerDip);Check(filterLabel.ActualWidth+.5>=filterGlyphs.WidthIncludingTrailingWhitespace,"filter label remains complete beside standard arrow "+theme+" "+width);
                var sortArrow=All<System.Windows.Shapes.Path>(All<ComboBox>(page).Single(c=>c.Name=="GallerySort")).Single(a=>a.Data!=null&&Math.Abs(a.Data.Bounds.Width-8)<.01&&Math.Abs(a.Data.Bounds.Height-4)<.01);
                double standardCenter=sortArrow.TranslatePoint(new Point(0,sortArrow.ActualHeight/2),All<ComboBox>(page).Single(c=>c.Name=="GallerySort")).Y;
                double standardRight=All<ComboBox>(page).Single(c=>c.Name=="GallerySort").ActualWidth-sortArrow.TranslatePoint(new Point(sortArrow.ActualWidth,0),All<ComboBox>(page).Single(c=>c.Name=="GallerySort")).X;
                foreach(var arrowControl in new FrameworkElement[]{filter,All<ComboBox>(page).Single(c=>c.Name=="GallerySort"),All<ComboBox>(page).Single(c=>c.Name=="GalleryLayout")})
                {
                    var arrow=All<System.Windows.Shapes.Path>(arrowControl).Single(a=>a.Data!=null&&Math.Abs(a.Data.Bounds.Width-8)<.01&&Math.Abs(a.Data.Bounds.Height-4)<.01);double right=arrowControl.ActualWidth-arrow.TranslatePoint(new Point(arrow.ActualWidth,0),arrowControl).X;double center=arrow.TranslatePoint(new Point(0,arrow.ActualHeight/2),arrowControl).Y;
                    bool matches=arrow.Data.ToString(System.Globalization.CultureInfo.InvariantCulture)==sortArrow.Data.ToString(System.Globalization.CultureInfo.InvariantCulture)&&Math.Abs(arrow.StrokeThickness-1.3)<.001&&arrow.Margin.Right==14&&Math.Abs(right-standardRight)<.75&&Math.Abs(center-arrowControl.ActualHeight/2)<.75&&Math.Abs(center-standardCenter)<.75&&((SolidColorBrush)arrow.Stroke).Color==((SolidColorBrush)sortArrow.Stroke).Color;Console.WriteLine("WPF toolbar arrow metrics "+theme+" "+width+" standardRight="+standardRight+" "+ArrowMetrics(arrowControl,sortArrow));if(!matches)ToolbarFailure(chat,page,theme,sortArrow);Check(matches,"dropdown arrow geometry weight inset center and theme match "+arrowControl.Name+" "+theme+" "+width+" (right "+right.ToString("0.0")+")");
                }
                foreach(string name in new[]{"GallerySort","GalleryLayout"})
                {
                    var combo=All<ComboBox>(page).Single(c=>c.Name==name);
                    for(int index=0;index<combo.Items.Count;index++)
                    {
                        combo.IsDropDownOpen=true;await Task.Delay(15);combo.SelectedIndex=index;combo.IsDropDownOpen=false;await Task.Delay(40);combo.UpdateLayout();
                        var presenter=(ContentPresenter)combo.Template.FindName("selection",combo);var text=new FormattedText(combo.SelectedItem.ToString(),System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface(combo.FontFamily,combo.FontStyle,combo.FontWeight,combo.FontStretch),combo.FontSize,Ui.Ink,VisualTreeHelper.GetDpi(combo).PixelsPerDip);
                        Check(presenter.ActualWidth+.5>=text.WidthIncludingTrailingWhitespace,"toolbar renders complete "+combo.SelectedItem+" glyphs "+theme+" "+width+" (available "+presenter.ActualWidth.ToString("0.0")+", text "+text.WidthIncludingTrailingWhitespace.ToString("0.0")+")");
                    }
                }
                await CaptureGallery(chat,page,"gallery-toolbar-"+theme+"-"+width+"-dpi"+(int)Math.Round(VisualTreeHelper.GetDpi(chat).DpiScaleX*100)+".png");Capture(chat,"gallery-toolbar-"+theme+"-"+width+".png");
            }
            chat.Width=1000;ThemeManager.Apply("light");
        }
        static async Task ToolbarTextRun()
        {
            root=Path.Combine(Directory.GetCurrentDirectory(),"work","image-ui-evidence");Directory.CreateDirectory(root);var settings=new PetSettings{AutoUpdate=false,GreetingEnabled=false,AiGreetingEnabled=false,OnboardingState="completed",ThemeMode="light"};foreach(var key in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[key]="";pet=new PetWindow(null,settings,new SettingsStore(Path.Combine(root,"toolbar-data-"+Guid.NewGuid().ToString("N"),"settings.json")),null);var chat=new ChatWindow(pet);chat.Show();chat.ShowImagesPage();await Task.Delay(40);var page=All<ImageWorkspacePage>(chat).Single();Click(Button(page,"ImageGalleryTab"));int[] heights={480,220,380,180,320,500,240,360};string longPrompt="Gallery visual fixture "+new string('W',1200);
            for(int i=0;i<heights.Length;i++)
                pet.ImageStore.Save(LayoutPicture(320,heights[i],i),new GeneratedImage{Prompt=i==0?longPrompt:"Gallery visual fixture "+i,Model="UI fixture"},true);
            for(int wait=0;wait<1000&&All<ImageGalleryTile>(page).Count()!=8;wait++)await Task.Delay(10);Check(All<ImageGalleryTile>(page).Count()==8,"focused gallery visual fixture loads eight mixed-aspect images");
            var longTile=All<ImageGalleryTile>(page).Single(tile=>tile.Asset.Prompt==longPrompt);
            var popup=(ToolTip)longTile.ToolTip;
            var excerpt=(TextBlock)popup.Content;
            excerpt.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            Check(excerpt.DesiredSize.Width<=350&&excerpt.DesiredSize.Height<=108&&excerpt.TextWrapping==TextWrapping.Wrap&&
                excerpt.TextTrimming==TextTrimming.CharacterEllipsis&&excerpt.Text==longPrompt,
                "gallery tooltip constrains long prompt width and height while retaining the original prompt");
            await ToolbarTextChecks(chat,page);var stateFilter=Button(page,"ImageGalleryFilter");chat.Activate();stateFilter.Focus();await SettleLayout(chat);Console.WriteLine("Filter state capture keyboardFocused="+stateFilter.IsKeyboardFocused);Capture(chat,"gallery-filter-keyboard-focus.png");stateFilter.IsEnabled=false;await SettleLayout(chat);Console.WriteLine("Filter state capture enabled="+stateFilter.IsEnabled+" rootOpacity="+All<Grid>(stateFilter).Single(g=>g.Name=="root").Opacity);Capture(chat,"gallery-filter-disabled.png");stateFilter.IsEnabled=true;foreach(string theme in new[]{"light","dark"}){ThemeManager.Apply(theme);chat.Width=1220;await Task.Delay(40);await Layout(page,0);await CaptureGallery(chat,page,"gallery-masonry-"+theme+".png");await Layout(page,1);await CaptureGallery(chat,page,"gallery-grid-"+theme+".png");}await Layout(page,0);chat.Width=560;await Task.Delay(40);await CaptureGallery(chat,page,"gallery-masonry-narrow.png");chat.Close();pet.Close();pet=null;Console.WriteLine("Toolbar text checks: "+checks+" passed");
        }
        sealed class Handler:HttpMessageHandler
        {
            internal TaskCompletionSource<bool> Entered=new TaskCompletionSource<bool>(),Release=new TaskCompletionSource<bool>();internal byte[] Bytes;internal string RequestedBody;internal bool Fail;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel){RequestedBody=await request.Content.ReadAsStringAsync();Entered.TrySetResult(true);using(cancel.Register(()=>Release.TrySetCanceled()))await Release.Task;cancel.ThrowIfCancellationRequested();if(Fail)return new HttpResponseMessage(HttpStatusCode.BadRequest){Content=new StringContent("fixture rejection")};return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("{\"data\":[{\"b64_json\":\""+Convert.ToBase64String(Bytes)+"\"}]}")};}
            internal void Reset(){Entered=new TaskCompletionSource<bool>();Release=new TaskCompletionSource<bool>();}
        }
        static async Task Run(string sourceImage)
        {
            root=Path.Combine(Directory.GetCurrentDirectory(),"work","image-ui-evidence");Directory.CreateDirectory(root);var cfg=new PetSettings{AutoUpdate=false,GreetingEnabled=false,AiGreetingEnabled=false,ShowPredictedMessages=false,ReadReplies=false,OnboardingState="completed",ThemeMode="light"};foreach(string id in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[id]="";
            string data=Path.Combine(root,"data-"+Guid.NewGuid().ToString("N"));pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(data,"settings.json")),null);var chat=new ChatWindow(pet);chat.Show();await Task.Delay(100);Check(Button(chat,"ShellImages").IsVisible,"left icon rail exposes Images page");Click(Button(chat,"ShellImages"));await SettleLayout(chat);Check(chat.CurrentPage=="images","Images route opens in original window");var page=All<ImageWorkspacePage>(chat).Single();Check(Button(chat,"ConfigureImageService").IsVisible,"empty workspace offers service configuration");
            Check(All<Grid>(page).Any(g=>g.Name=="ImageGenerationLayout")&&All<Border>(page).Any(b=>b.Name=="ImagePromptComposer"),"generation places parameters beside preview with a floating composer");
            Capture(chat,"generation-empty-light.png");
            Click(Button(chat,"ImageGalleryTab"));await Task.Delay(40);Check(All<Grid>(page).Count(g=>g.Name=="ImageGalleryToolbar")==1&&Button(page,"ImageGalleryFilter").IsVisible,"gallery exposes one compact filter toolbar");Check(!Button(page,"GalleryTrashSelected").IsEnabled,"gallery trash is disabled without selection");Click(Button(chat,"ImageGenerateTab"));await Task.Delay(40);Click(Button(chat,"ImageGalleryTab"));await Task.Delay(40);Check(All<TextBlock>(page).Any(t=>t.Text.StartsWith("图库中还没有")),"generation and gallery tabs can be revisited without reparenting errors");
            var provider=new ImageGenerationProvider{Name="Compatible test / custom model",Connection=new ConnectionSettings{BaseUrl="https://unused.invalid/v1",Model="custom-image-model"}};cfg.ImageProviders=new List<ImageGenerationProvider>{provider};cfg.ActiveImageProviderId=provider.Id;Click(Button(chat,"ShellHome"));Click(Button(chat,"ShellImages"));Click(Button(chat,"ImageGenerateTab"));await Task.Delay(50);page.UpdateLayout();Check(ReferenceEquals(All<ComboBox>(page).Single(c=>c.Name=="ImageServicePicker").SelectedItem,provider),"returning from settings resolves service from current provider list");All<TextBox>(page).Single(t=>t.Name=="ImagePrompt").Text="A blue ceramic cup";Check(!Button(chat,"ImageReferenceUpload").IsEnabled,"reference editing requires configured provider capability");
            Check(ReferenceEquals(pet.Workspaces.ImageTasks,pet.ImageTasks)&&ReferenceEquals(pet.Conversation.ImageTasks,pet.ImageTasks),"application sessions share one queue");Check(pet.Conversation.ImageConversationId.StartsWith("history:")&&!pet.Conversation.ImageConversationId.Contains(pet.Store.DirectoryPath),"standalone WPF image owner binds private stable history identity");byte[] bytes=sourceImage==null?LayoutPicture(960,640,2):File.ReadAllBytes(sourceImage);var handler=new Handler{Bytes=bytes};var client=new ImageGenerationClient(pet.ImageStore,handler,null);typeof(PetWindow).GetField("imageClient",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,client);var tasks=new ImageGenerationTaskManager(new ImageGenerationTaskStore(data),pet.ImageStore,client,new ImageAssetUsageRegistry());await tasks.RestoreAsync(CancellationToken.None);typeof(PetWindow).GetField("imageTasks",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,tasks);pet.Conversation.ImageTasks=tasks;pet.Workspaces.ImageTasks=tasks;var pending=page.GenerateAsync();await handler.Entered.Task;await Task.Delay(50);Capture(chat,"generation-pending-light.png");ThemeManager.Apply("dark");await Task.Delay(40);Capture(chat,"generation-pending-dark.png");ThemeManager.Apply("light");await MotionChecks(pet.ImageTasks.List().Last().Id);Click(Button(chat,"ShellHome"));handler.Release.TrySetResult(true);await pending;Check(chat.CurrentPage=="home"&&pet.ImageStore.List().Count==1,"generation survives navigating back to chat");Click(Button(chat,"ShellImages"));var wideResult=await WaitForWorkspacePreview(chat,page);Check(All<ImageGenerationPendingCard>(page).Any(c=>All<WorkspaceImagePreview>(c).Any()&&!c.ClockRunning),"SuccessReplacesPlaceholderInPlace and stops frame clock");GenerationCheck(wideResult.ActualWidth>300,chat,page,"workspace result uses large preview surface");await Task.Delay(220);var resultComposer=All<Border>(page).Single(b=>b.Name=="ImagePromptComposer");Check(resultComposer.TranslatePoint(new Point(0,resultComposer.ActualHeight),page).Y<=page.ActualHeight+1,"wide completed preview keeps floating composer inside viewport");Capture(chat,"generation-result-light.png");ThemeManager.Apply("dark");await Task.Delay(40);Capture(chat,"generation-result-dark.png");await CompletedGenerationLayoutChecks(chat,page);chat.Width=1000;ThemeManager.Apply("light");Click(Button(chat,"ImageGalleryTab"));await Task.Delay(60);var image=pet.ImageStore.List().Single();Check(All<ImageGalleryTile>(page).Count()==1,"gallery lists generated asset");await CaptureGallery(chat,page,"gallery-light.png");
            ThemeManager.Apply("dark");await Task.Delay(60);await CaptureGallery(chat,page,"gallery-dark.png");chat.Width=560;await Task.Delay(60);await CaptureGallery(chat,page,"gallery-narrow.png");Check(Button(chat,"ImageGalleryTab").ActualWidth>0,"gallery tabs remain usable in a narrow window");chat.Width=1000;ThemeManager.Apply("light");
            All<ImageGalleryTile>(page).Single().OpenDetails();await Task.Delay(60);Check(All<Border>(chat).Any(b=>b.Name=="ChatImagePreviewOverlay"),"gallery image opens zoom and pan preview");Check(Button(chat,"ChatPreviewSaveOriginal").IsVisible&&Button(chat,"ChatPreviewCopyImage").IsVisible,"preview offers save original and bitmap copy");Capture(chat,"image-preview.png");Click(Button(chat,"ChatPreviewZoomIn"));Click(Button(chat,"ChatPreviewClose"));
            All<ImageGalleryTile>(page).Single().OpenDetails();await Task.Delay(40);Check(All<TextBox>(chat).Any(t=>t.Name=="GeneratedImageDetailPrompt"),"thumbnail click displays prompt and image metadata details");Click(Button(chat,"ChatPreviewRegenerate"));await Task.Delay(40);Check(All<TextBox>(page).Single(t=>t.Name=="ImagePrompt").Text==image.Prompt&&pet.ImageStore.List().Count==1,"regenerate prepares a new explicit request without auto charging");var missing=image.Copy();missing.ReferenceImageId="missing-reference";page.Prepare(missing);int acceptedBefore=tasks.List().Count;await page.GenerateAsync();Check(tasks.List().Count==acceptedBefore&&Button(page,"ImageReferenceRemove").IsVisible,"missing original reference blocks paid requests and offers explicit removal");Click(Button(page,"ImageReferenceRemove"));var privateReference=pet.ImageStore.SaveReference(bytes,new GeneratedImage{Prompt="reference safeguard fixture"},true);var unsupported=image.Copy();unsupported.ReferenceImageId=privateReference.Id;page.Prepare(unsupported);await page.GenerateAsync();Check(tasks.List().Count==acceptedBefore&&Button(page,"ImageReferenceRemove").IsVisible,"unsupported reference service blocks requests while retaining removal");Click(Button(page,"ImageReferenceRemove"));handler.Reset();var canceled=page.GenerateAsync();await handler.Entered.Task;Click(Button(page,"CancelImageGeneration"));await canceled;Check(pet.ImageStore.List().Count==1,"cancel produces no fake completed asset");
            await GalleryLayouts(chat,page);await ToolbarTextChecks(chat,page);await GallerySelectionPerformance(chat,page);await GroupChecks(image,handler);Click(Button(chat,"ShellHome"));ChatMessage user;var reply=pet.Conversation.History.BeginTurn("Draw a cup","text",out user);pet.Conversation.History.AttachGeneratedImage(reply.Id,image);pet.Conversation.History.Update(reply.Id,"图片已生成。","complete");chat.ReloadHistory();await Task.Delay(100);Check(All<GeneratedImageCard>(chat).Any(),"assistant reply renders an image card in chat");Capture(chat,"chat-generated-image.png");
            pet.ShowImageConfiguration();await Task.Delay(90);Check(Button(chat,"AiImageTab").IsVisible&&All<TextBox>(chat).Any(t=>t.Name=="ImageModelSearch"),"model settings exposes independent image generation tab");await CheckImagePresetsAsync(chat);Capture(chat,"image-settings.png");ThemeManager.Apply("dark");await Task.Delay(50);Capture(chat,"image-settings-dark.png");chat.Width=560;await Task.Delay(60);var imageEditor=All<ImageGenerationSettings>(chat).Single();Check(Grid.GetRow(All<Border>(imageEditor).Single(b=>b.Name=="ImageProviderDetails"))==2,"narrow image configuration stacks provider rail above form");Capture(chat,"image-settings-narrow.png");chat.Width=1000;ThemeManager.Apply("light");
            handler.Reset();cfg.ImageProviders.Single(p=>p.Id==cfg.ActiveImageProviderId).Protocol="openai";var detachedPage=new ImageWorkspacePage(pet);var detachedHost=new Window{Content=detachedPage,Width=650,Height=500};detachedHost.Show();await Task.Delay(40);var shortScroll=All<ScrollViewer>(detachedPage).SingleOrDefault(v=>v.Name=="ImageGenerationScroll");Check(shortScroll!=null&&shortScroll.ScrollableHeight>0,"short generation window scrolls to keep composer accessible");shortScroll.ScrollToBottom();await Task.Delay(20);Check(Button(detachedPage,"StartImageGeneration").TranslatePoint(new Point(0,Button(detachedPage,"StartImageGeneration").ActualHeight),detachedHost).Y<=detachedHost.ActualHeight,"short window scroll reaches generation action");All<TextBox>(detachedPage).Single(t=>t.Name=="ImagePrompt").Text="survive view close";var detached=detachedPage.GenerateAsync();await handler.Entered.Task;string detachedJob=tasks.List().Last().Id;detachedPage.Dispose();detachedHost.Close();Check(!handler.Release.Task.IsCanceled&&tasks.Get(detachedJob)!=null,"ViewCloseKeepsTaskAccessible: disposing actual page does not cancel HTTP");handler.Release.TrySetResult(true);await detached;Check(tasks.Get(detachedJob).State==ImageGenerationTaskState.Succeeded,"closed page result completes in shared manager");
            handler.Reset();int imageCount=pet.ImageStore.List().Count;var testDispatch=imageEditor.Dispatcher.BeginInvoke(new Action(delegate{var options=app.Windows.OfType<Window>().Single(w=>w.Name=="ImageModelOptionsDialog");Click(Button(options,"TestImageGeneration"));options.DialogResult=false;}),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Click(All<Button>(imageEditor).First(b=>b.Name=="EditImageModel"));await testDispatch.Task;await handler.Entered.Task;var providerList=All<ListBox>(imageEditor).Single(l=>l.Name=="ImageProviderPicker");while(providerList.Items.OfType<ListBoxItem>().Any(item=>item.Tag is ImageGenerationProvider)){var confirmationDispatch=app.Dispatcher.BeginInvoke(new Action(delegate{var confirm=app.Windows.OfType<Window>().Single(w=>w.Name=="RemoveImageProviderDialog");Click(Button(confirm,"ConfirmRemoveImageProvider"));}));Click(Button(imageEditor,"RemoveImageProvider"));await Task.Delay(30);}await Task.Delay(100);Check(handler.Release.Task.IsCanceled&&pet.ImageStore.List().Count==imageCount,"removing providers cancels in-flight test before hiding its controls");Check(await imageEditor.SaveAsync(),"empty provider list can be saved without creating a phantom draft");
            using(var questions=new AgentQuestionController())using(var questionSurface=new AgentQuestionSurface(questions,r=>r.SessionId=="original")){var wait=questions.AskAsync(new AgentQuestionRequest{SessionId="original",TaskId="task",CallId="call",Question="Choose a target",Options=new[]{"Windows","Mac"}},CancellationToken.None);questionSurface.Refresh();var card=All<AgentQuestionCard>(questionSurface);Check(questionSurface.Visibility==Visibility.Visible,"question card waits for answer");Check(questions.Submit("original","task","call",new AgentQuestionAnswer{OptionIndex=0})&&(await wait).Text=="Windows","question answer resumes original request");}
            var questionsAfterClose=pet.QuestionController;
            var waiting=questionsAfterClose.AskAsync(new AgentQuestionRequest
            {
                SessionId="closing-session",TaskId="closing-task",CallId="closing-call",
                Question="Wait before continuing",Options=new[]{"One","Two"}
            },CancellationToken.None);
            chat.Close();
            Check(!waiting.IsCompleted&&questionsAfterClose.Requests.Count==1,
                "closing the final WPF chat keeps its question pending");
            pet.Close();
            Check(await Task.WhenAny(waiting,Task.Delay(TimeSpan.FromSeconds(10)))==waiting&&
                waiting.IsCanceled&&questionsAfterClose.Requests.Count==0,
                "exiting DeskPet cancels the pending question");
            pet=null;
            Console.WriteLine("Image generation UI tests: "+checks+" passed");
        }
        static byte[] LayoutPicture(int width,int height,int hue)
        {
            var visual=new DrawingVisual();using(var draw=visual.RenderOpen()){draw.DrawRectangle(new LinearGradientBrush(Color.FromRgb((byte)(40+hue*15),100,160),Color.FromRgb(200,(byte)(80+hue*12),120),45),null,new Rect(0,0,width,height));draw.DrawEllipse(new SolidColorBrush(Color.FromArgb(100,255,255,255)),null,new Point(width*.55,height*.45),width*.3,Math.Min(width,height)*.28);}
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var output=new MemoryStream()){encoder.Save(output);return output.ToArray();}
        }
        static async Task CheckImagePresetsAsync(ChatWindow chat)
        {
            var editor=All<ImageGenerationSettings>(chat).Single();
            Check(editor.ColumnDefinitions.Count==2 && All<ListBox>(editor).Any(l=>l.Name=="ImageProviderPicker"),"image provider and model columns present");
            Action<Window> edit=dialog=>{
                Capture(dialog,"image-model-options.png");All<TextBox>(dialog).Single(t=>t.Name=="ImageModelDisplayName").Text="Custom image model";
                All<TextBox>(dialog).Single(t=>t.Name=="ImageReferenceLimit").Text="2";Click(Button(dialog,"SaveImageModel"));
            };
            var editOperation=editor.Dispatcher.BeginInvoke(new Action(()=>edit(app.Windows.Cast<Window>().Single(w=>w.Name=="ImageModelOptionsDialog"))),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Click(All<Button>(editor).First(b=>b.Name=="EditImageModel"));await editOperation.Task;await editor.SaveAsync();await Task.Delay(220);editor=All<ImageGenerationSettings>(chat).Single();editor.UpdateLayout();
            var saved=new SettingsStore(Path.Combine(pet.Store.DirectoryPath,"settings.json")).Load().SelectedImageProvider();
            Check(saved.ReferenceLimit==2 && saved.ModelDisplayName=="Custom image model","edited model options survive settings reload");
            await CaptureDialog(editor,"ImageModelOptionsDialog","image-add-model.png",()=>Click(Button(editor,"AddImageModel")));
            await CaptureDialog(editor,"RemoveImageModelDialog","image-remove-model.png",()=>Click(All<Button>(editor).First(b=>b.Name=="RemoveImageModel")));
            await CaptureDialog(editor,"ImageServiceConnectionDialog","image-connection.png",()=>Click(All<Button>(editor).First(b=>b.Name=="EditImageConnection")));
            await CaptureDialog(editor,"","image-provider-picker.png",()=>Click(Button(editor,"AddImageProvider")));
        }
        static async Task CaptureDialog(FrameworkElement owner,string name,string filename,Action open){
            var result=new TaskCompletionSource<bool>();var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
            int checks=0;
            timer.Tick+=delegate{
                var window=app.Windows.Cast<Window>().FirstOrDefault(w=>(name=="voice"?All<Button>(w).Any(x=>x.Name=="CancelModelConfiguration"):name.Length==0?w is ProviderPickerWindow:w.Name==name)&&w.IsVisible&&w.IsLoaded&&w.ActualWidth>10&&w.ActualHeight>10);
                if(window==null){if(++checks<80)return;timer.Stop();result.TrySetException(new Exception("Missing dialog "+filename));return;}
                timer.Stop();try{Capture(window,filename);result.TrySetResult(true);}catch(Exception ex){result.TrySetException(ex);}finally{window.DialogResult=false;}
            };
            timer.Start();open();await result.Task;Check(File.Exists(Path.Combine(root,filename)),"rendered "+filename);
        }
        static async Task WaitForImageUi(Func<bool> condition){
            for(int i=0;i<500 && !condition();i++)await Task.Delay(20);
            if(!condition())throw new TimeoutException("Image settings did not reach the expected state.");
        }
        sealed class RecordingExecutor : IImageGenerationExecutor
        {
            internal ImageGenerationClient Client;internal ImageGenerationProvider Last;
            public Task<GeneratedImage> GenerateAsync(ImageGenerationRequest request,IProgress<ImageGenerationPhase> phase,CancellationToken token){
                Last=request.Provider.Copy();return Client.GenerateAsync(request,phase,token);
            }
        }
        static async Task TestModelDialog(Button open,Action<Window> inspect){
            var operation=app.Dispatcher.BeginInvoke(new Action(delegate{
                var dialog=app.Windows.OfType<Window>().Single(w=>w.Name=="ImageModelOptionsDialog");
                try{inspect(dialog);}finally{dialog.DialogResult=false;}
            }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Click(open);await operation.Task;
        }
        static async Task CheckModalRequests(ImageGenerationSettings editor,ImageGenerationProvider current,RecordingExecutor log,Handler handler,ImageGenerationTaskManager manager){
            string oldSize=current.Size,oldQuality=current.Quality;int oldLimit=current.ReferenceLimit;
            Func<Button> rowTest=()=>All<Button>(editor).First(b=>b.Name=="TestImageGeneration");
            await TestModelDialog(All<Button>(editor).First(b=>b.Name=="EditImageModel"),dialog=>{
                All<ComboBox>(dialog).Single(b=>b.Name=="ImageProviderSize").Text="1536x1024";
                All<ComboBox>(dialog).Single(b=>b.Name=="ImageProviderQuality").Text="high";
                All<ComboBox>(dialog).Single(b=>!b.IsEditable).SelectedIndex=1;
                All<TextBox>(dialog).Single(b=>b.Name=="ImageReferenceLimit").Text="3";
                Click(Button(dialog,"TestImageGeneration"));
            });
            await WaitForImageUi(()=>handler.Entered.Task.IsCompleted);handler.Release.TrySetResult(true);await WaitForImageUi(()=>rowTest().IsEnabled);
            Check(handler.RequestedBody.Contains("1536x1024") && handler.RequestedBody.Contains("high") && log.Last.SupportsEdits && !log.Last.AutoReferenceSupport && !log.Last.AutoReferenceLimit && log.Last.ReferenceLimit==3,"model test submits the unsaved dimensions, quality and reference policy");
            Check(!editor.HasUnsavedChanges && current.Size==oldSize && current.Quality==oldQuality && current.ReferenceLimit==oldLimit,"cancel after testing preserves saved configuration and page draft");
            handler.Reset();int before=manager.List().Count;
            await TestModelDialog(Button(editor,"AddImageModel"),dialog=>{
                var run=Button(dialog,"TestImageGeneration");Click(run);Check(manager.List().Count==before&&!handler.Entered.Task.IsCompleted,"empty custom model sends no test");
                All<TextBox>(dialog).Single(b=>b.Name=="ImageProviderModel").Text="fixture-unsaved-new-model";Check(run.IsEnabled,"new model can be tested before saving");Click(run);
            });
            await WaitForImageUi(()=>handler.Entered.Task.IsCompleted);handler.Release.TrySetResult(true);await WaitForImageUi(()=>rowTest().IsEnabled);
            Check(handler.RequestedBody.Contains("fixture-unsaved-new-model")&&!editor.HasUnsavedChanges,"new model test uses entered ID and cancel discards it");handler.Reset();
        }
        static async Task CheckImageRows(ChatWindow host,ImageGenerationSettings editor,ImageGenerationProvider active,ImageGenerationProvider other){
            var list=All<ListBox>(editor).Single(l=>l.Name=="ImageProviderPicker");
            Func<ListBoxItem[]> rows=()=>list.Items.OfType<ListBoxItem>().Where(i=>i.Tag!=null).ToArray();
            Func<ListBoxItem,string> brush=i=>((Border)i.Content).Background.ToString();
            string selectedBrush=brush((ListBoxItem)list.SelectedItem);
            list.SelectedItem=rows().Single(i=>i.Tag is TextProviderSettings);await SettleLayout(host);
            Check(brush((ListBoxItem)list.SelectedItem)==selectedBrush && !editor.HasUnsavedChanges,"subscription selection highlights the row without creating a model draft");
            list.SelectedItem=rows().First(i=>i.Tag is ImageGenerationProvider && ((ImageGenerationProvider)i.Tag).Id==other.Id);await SettleLayout(host);
            Check(rows().Count(i=>brush(i)==selectedBrush)==1 && brush((ListBoxItem)list.SelectedItem)==selectedBrush,"switching back to API moves the highlight off the subscription row");
            Check(rows().Last().Tag is TextProviderSettings && pet.Settings.ActiveImageProviderId==active.Id,"browsing keeps subscriptions below APIs and preserves the active model");
            Check(All<Button>(editor).Count(b=>b.Name=="TestImageGeneration" && b.IsVisible)==2,"both configured models in a provider retain independent row test controls");
            var handler=new Handler{Bytes=LayoutPicture(320,200,1),Fail=true};var client=new ImageGenerationClient(pet.ImageStore,handler,null);
            var recording=new RecordingExecutor{Client=client};
            var manager=new ImageGenerationTaskManager(new ImageGenerationTaskStore(pet.Store.DirectoryPath),pet.ImageStore,recording,new ImageAssetUsageRegistry());await manager.RestoreAsync(CancellationToken.None);
            typeof(PetWindow).GetField("imageTasks",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,manager);
            var result=All<StackPanel>(editor).Single(v=>v.Name=="ImageTestResult");
            Check(!result.IsVisible && result.ActualHeight==0,"idle test preview reserves no vertical space");
            var clickedModel=pet.Settings.ImageProviders.Single(p=>p.GroupId==other.GroupId&&p.Id!=other.Id);
            Func<Button> test=()=>All<Button>(editor).Single(b=>b.Name=="TestImageGeneration" && Equals(b.Tag,clickedModel.Id));
            await CheckModalRequests(editor,other,recording,handler,manager);
            Click(test());await WaitForImageUi(()=>handler.Entered.Task.IsCompleted);handler.Release.TrySetResult(true);
            await WaitForImageUi(()=>test().IsEnabled);Check(handler.RequestedBody.Contains(clickedModel.Connection.Model) && !handler.RequestedBody.Contains(other.Connection.Model) && pet.Settings.ActiveImageProviderId==active.Id,"testing a noncurrent model sends the clicked model and preserves the default");
            Check(manager.List().Any(x=>x.State==ImageGenerationTaskState.Failed),"failed generation exposes retry on the same model");
            handler.Fail=false;handler.Reset();Click(test());await WaitForImageUi(()=>handler.Entered.Task.IsCompleted && All<ImageGenerationPendingCard>(result).Any());
            foreach(var theme in new[]{"light","dark"}){
                ThemeManager.Apply(theme);foreach(int width in new[]{1256,790}){
                    host.Width=width;await Task.Delay(150);result.BringIntoView();await SettleLayout(host);
                    var card=All<ImageGenerationPendingCard>(result).Single();var detail=All<Border>(editor).Single(b=>b.Name=="ImageProviderDetails");
                    var cancel=All<Button>(card).Single();var label=All<TextBlock>(card).Where(t=>t.Parent is StackPanel).ToArray();
                    Check(Math.Abs(card.TranslatePoint(new Point(card.ActualWidth/2,0),detail).X-detail.ActualWidth/2)<2 && Math.Abs(cancel.TranslatePoint(new Point(cancel.ActualWidth/2,0),detail).X-detail.ActualWidth/2)<2 && label.All(t=>t.TextAlignment==TextAlignment.Center && Math.Abs(t.TranslatePoint(new Point(t.ActualWidth/2,0),detail).X-detail.ActualWidth/2)<2),"preview, status, elapsed time and cancel centered "+theme+" "+width);
                    Capture(host,"image-row-preview-"+theme+"-"+width+".png");
                }
            }
            Click(All<Button>(All<ImageGenerationPendingCard>(result).Single()).Single());await WaitForImageUi(()=>handler.Release.Task.IsCanceled && test().IsEnabled);
            Check(manager.List().Any(x=>x.State==ImageGenerationTaskState.Canceled),"model row cancel reaches the pending generation request");
            handler.Reset();Click(test());await WaitForImageUi(()=>handler.Entered.Task.IsCompleted);handler.Release.TrySetResult(true);await WaitForImageUi(()=>test().IsEnabled);
            Check(manager.List().Any(x=>x.State==ImageGenerationTaskState.Succeeded),"retry after cancellation displays the generated image");
            ThemeManager.Apply("light");host.Width=1256;
            var listener=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);listener.Start();
            try{
                string address="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/v1";
                var incoming=listener.AcceptTcpClientAsync();
                var edit=editor.Dispatcher.BeginInvoke(new Action(delegate{
                    var dialog=app.Windows.OfType<Window>().Single(w=>w.Name=="ImageServiceConnectionDialog");
                    All<TextBox>(dialog).Single(t=>t.Name=="ImageServiceUrl").Text=address;Click(Button(dialog,"ImageServiceConfirmConnection"));
                }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Click(Button((ListBoxItem)list.SelectedItem,"EditImageConnection"));await edit.Task;
                Click(Button(editor,"FetchImageModels"));await WaitForImageUi(()=>incoming.IsCompleted);
                using(var socket=await incoming)using(var stream=socket.GetStream())using(var reader=new StreamReader(stream)){
                    string start=await reader.ReadLineAsync();Check(start.StartsWith("GET /v1/models "),"fetch uses the selected provider catalog endpoint");
                    while(!String.IsNullOrEmpty(await reader.ReadLineAsync())){}
                    string body="{\"data\":[{\"id\":\"fixture-image-candidate\"}]}";
                    var response=System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: "+body.Length+"\r\nConnection: close\r\n\r\n"+body);
                    await stream.WriteAsync(response,0,response.Length);
                }
                await WaitForImageUi(()=>All<DockPanel>(editor).Any(p=>p.Name=="ImageDiscovery"));await SettleLayout(host);
                var remote=All<DockPanel>(editor).Single(p=>p.Name=="ImageDiscovery");var search=All<TextBox>(editor).Single(t=>t.Name=="ImageModelSearch");var status=All<TextBlock>(editor).Single(t=>t.Name=="ImageProviderNotice");
                var parent=All<Border>(editor).Single(v=>v.Name=="ImageProviderDetails");var left=search.TranslatePoint(new Point(),parent).X;
                Check(Math.Abs(remote.TranslatePoint(new Point(),parent).X-left)<1 && Math.Abs(status.TranslatePoint(new Point(),parent).X-left)<1 && Math.Abs(remote.ActualWidth-(parent.ActualWidth-2*left))<1,"discovered model picker and result notice share the search insets");
                remote.BringIntoView();await SettleLayout(host);Capture(host,"image-catalog-insets.png");
            }finally{listener.Stop();}
            list.SelectedItem=rows().First(i=>i.Tag is ImageGenerationProvider && ((ImageGenerationProvider)i.Tag).Id==active.Id);await SettleLayout(host);
        }
        static async Task SettingsOnly(){
            root=Path.Combine(Directory.GetCurrentDirectory(),"work","media-final-evidence");Directory.CreateDirectory(root);
            var cfg=new PetSettings{AutoUpdate=false,GreetingEnabled=false,ReadReplies=false,OnboardingState="completed",ThemeMode="light"};
            foreach(string id in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[id]="";
            foreach(var kind in new[]{"speech","live"}){
                var audio=new TextProviderSettings{Name=kind=="speech"?"OpenAI":"Gemini Live",Connection=new ConnectionSettings{BaseUrl=kind=="speech"?"https://api.openai.com/v1":"wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent",Protocol=kind=="speech"?"openai":"gemini-live",Model=kind=="speech"?"gpt-4o-mini-tts":"gemini-3.8-live"}};
                audio.Models.Add(audio.Connection.Model);audio.ModelVoices[audio.Connection.Model]=kind=="speech"?"coral":"Kore";cfg.ApplyProviders(kind,new List<TextProviderSettings>{audio},audio.Id,audio.Connection.Copy());
            }
            cfg.TextProviders.Add(new TextProviderSettings{Name="GitHub Copilot",BrandId="copilot",Connection=new ConnectionSettings{Protocol="copilot-cli"}});
            var provider=ImageServicePresets.All.First(p=>p.Id=="gemini").CreateProvider();cfg.ImageProviders.Add(provider);cfg.ActiveImageProviderId=provider.Id;
            var other=ImageServicePresets.All.First(p=>p.Id=="openai").CreateProvider();other.GroupId=other.Id;cfg.ImageProviders.Add(other);
            var sibling=other.Copy();sibling.Id=Guid.NewGuid().ToString("N");sibling.Connection.Model="fixture-second-image";cfg.ImageProviders.Add(sibling);
            pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(root,"settings-only-"+Guid.NewGuid().ToString("N"),"settings.json")),null);
            var chat=new ChatWindow(pet);chat.Show();pet.ShowImageConfiguration();await Task.Delay(350);
            var host=app.Windows.OfType<ChatWindow>().First(w=>All<ImageGenerationSettings>(w).Any());host.Width=1256;host.Height=872;await SettleLayout(host);
            var imageEditor=All<ImageGenerationSettings>(host).Single();Check(All<Button>(imageEditor).Any(b=>b.Name=="TestImageGeneration" && b.IsVisible),"currently applied API model exposes a test button directly in its row");Capture(host,"image-settings.png");
            host.Width=790;await Task.Delay(160);await SettleLayout(host);
            var rail=All<Border>(imageEditor).Single(b=>b.Name=="ImageProviderRail");var detail=All<Border>(imageEditor).Single(b=>b.Name=="ImageProviderDetails");
            Check(Grid.GetRow(rail)<Grid.GetRow(detail),"narrow layout stacks providers above models");
            Capture(host,"image-settings-narrow.png");host.Width=1256;await Task.Delay(120);await SettleLayout(host);
            var settings=All<SettingsPage>(host).Single();
            foreach(string kind in new[]{"speech","live"}){
                settings.SelectAiSection(kind=="speech"?2:3);await Task.Delay(180);
                Capture(host,kind+"-settings.png");
                await CaptureDialog(host,"voice",kind+"-model-options.png",()=>Click(All<Button>(host).First(b=>b.Name=="EditConfiguredModel"&&b.IsVisible)));
            }
            settings.SelectCompanionSection(2);await Task.Delay(160);var volume=All<Slider>(host).Single(v=>v.Name=="VoiceVolume");volume.BringIntoView();await Task.Delay(120);
            Capture(host,"greeting-volume.png");settings.SelectAiSection(4);await Task.Delay(140);
            await CheckImagePresetsAsync(host);await CheckImageRows(host,All<ImageGenerationSettings>(host).Single(),provider,other);ThemeManager.Apply("dark");await Task.Delay(120);Capture(host,"image-settings-dark.png");host.Close();pet.Close();pet=null;
            Console.WriteLine("Image settings screenshots: "+root);
        }
        static async Task GallerySelectionPerformance(ChatWindow chat,ImageWorkspacePage page)
        {
            var bytes=LayoutPicture(2048,2048,3);
            for(int i=0;i<40;i++)pet.ImageStore.Save(bytes,new GeneratedImage{Prompt="performance fixture "+i,Model="large-image"},true);
            var search=(TextBox)typeof(ImageWorkspacePage).GetField("search",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(page);search.Text="performance fixture";Click(Button(chat,"ImageGalleryTab"));
            var clock=System.Diagnostics.Stopwatch.StartNew();while(clock.ElapsedMilliseconds<15000&&(All<ImageGalleryTile>(page).Count()!=40||All<ImageGalleryTile>(page).Any(t=>All<Image>(t).Single().Source==null)))await Task.Delay(20);
            var tiles=All<ImageGalleryTile>(page).ToArray();Check(tiles.Length==40&&tiles.All(t=>All<Image>(t).Single().Source!=null),"forty large-image gallery thumbnails settle");
            if(!Menu(page,"GalleryMultiSelect").IsChecked)await ChooseMenu(page,"GalleryMultiSelect");await Task.Delay(150);
            tiles=All<ImageGalleryTile>(page).ToArray();var thumbs=tiles.Select(t=>All<Image>(t).Single().Source).ToArray();var pick=All<Button>(tiles[0]).Single(b=>b.Name=="GalleryTileSelect");chat.Activate();Check(pick.Focus(),"gallery overlay accepts keyboard focus");
            clock.Restart();Click(pick);await Task.Delay(200);
            Check(tiles.All(t=>All<ImageGalleryTile>(page).Contains(t))&&tiles.Select((t,i)=>ReferenceEquals(All<Image>(t).Single().Source,thumbs[i])).All(v=>v),"selection reuses forty large-image tiles and decoded thumbnails");
            Check(pick.IsKeyboardFocused,"gallery selection preserves overlay keyboard focus");Console.WriteLine("Gallery selection 40x2048: "+clock.ElapsedMilliseconds+" ms including 200 ms observation");search.Text="";
        }
        static async Task GroupChecks(GeneratedImage source,Handler handler)
        {
            var completionView=new Border();var disabledCompletion=new ImageGenerationPendingCard(pet.ImageTasks,source.ImageJobId,()=>true,null,id=>completionView){MotionEnabled=false};var completionHost=new Window{Content=disabledCompletion,Width=280,Height=300,ShowInTaskbar=false};completionHost.Show();await Task.Delay(30);Check(!completionView.HasAnimatedProperties,"disabled per-control motion suppresses completion fade");completionHost.Close();
            var message=new ChatMessage("assistant",""){ImageGenerationTaskIds=new List<string>{"group-a","group-b","group-c"}};message.SetGeneratedImages(new List<GeneratedImage>());
            foreach(string id in message.ImageGenerationTaskIds){var copy=source.Copy();copy.Id=Guid.NewGuid().ToString("N");copy.ImageJobId=id;message.GeneratedImages.Add(pet.ImageStore.Save(pet.ImageStore.Read(source.Id),copy,true));}
            var view=new ChatMessageView(message,new StackPanel(),pet,new Window());var groupHost=new Window{Width=760,Height=700,Content=view,ShowInTaskbar=false};groupHost.Show();await Task.Delay(50);var group=All<GeneratedImageGroupCard>(view).Single();Click(All<Button>(group).Single(b=>b.Name=="GeneratedImageGroupSlot"&&(string)b.Tag=="group-b"));
            message.Update("streaming text","complete");view.Update(message);message.ImageGenerationTaskIds.Add("pending-slot");view.Update(message);await SettleLayout(groupHost);Check(ReferenceEquals(group,All<GeneratedImageGroupCard>(view).Single())&&group.SelectedId=="group-b","group and selected ID survive streaming text and appended tasks");Check((string)All<GeneratedImageCard>(group).Single().Tag==message.GeneratedImages[1].Id,"selected group actions own selected asset");
            message.GeneratedImages.Clear();view.Update(message);Check(All<GeneratedImageCard>(group).Any(),"retention-dropped task resolves completed asset through FindByJobId");
            handler.Reset();var running=await pet.ImageTasks.EnqueueAsync(new ImageGenerationTaskSubmission("group-running",new ImageGenerationRequest{Provider=pet.Settings.SelectedImageProvider(),Prompt="group fixture",Persistent=true},new ImageTaskOrigin()),CancellationToken.None);await handler.Entered.Task;var canceled=await pet.ImageTasks.EnqueueAsync(new ImageGenerationTaskSubmission("group-canceled",new ImageGenerationRequest{Provider=pet.Settings.SelectedImageProvider(),Prompt="queued fixture",Persistent=true},new ImageTaskOrigin()),CancellationToken.None);await pet.ImageTasks.CancelAsync(canceled.Id);message.ImageGenerationTaskIds.Add(running.Id);message.ImageGenerationTaskIds.Add(canceled.Id);view.Update(message);await Task.Delay(30);Click(All<Button>(group).Single(b=>b.Name=="GeneratedImageGroupSlot"&&(string)b.Tag==running.Id));await Task.Delay(30);Check(All<ImageGenerationPendingCard>(group).Any(),"mixed success and running slots switch to native pending card");Click(All<Button>(group).Single(b=>b.Name=="GeneratedImageGroupSlot"&&(string)b.Tag==canceled.Id));await Task.Delay(30);Check(All<TextBlock>(group).Any(t=>t.Text=="已取消"),"mixed canceled slot displays terminal state");Click(All<Button>(group).Single(b=>b.Name=="GeneratedImageGroupSlot"&&(string)b.Tag=="group-b"));await Task.Delay(30);var stableMain=All<GeneratedImageCard>(group).Single();var stableDetails=All<Expander>(stableMain).Single();stableDetails.IsExpanded=true;groupHost.Activate();var stableFocus=Button(stableMain,"PreviewGeneratedImage");Check(stableFocus.Focus(),"selected group action can receive keyboard focus");var stableSlots=All<Button>(group).Where(b=>b.Name=="GeneratedImageGroupSlot").ToArray();var stableThumbs=stableSlots.Select(b=>b.Content is Image?((Image)b.Content).Source:null).ToArray();await pet.ImageTasks.CancelAsync(running.Id);try{await running.Completion;}catch(OperationCanceledException){}view.Update(message);await Task.Delay(50);group.UpdateLayout();
            Check(ReferenceEquals(stableMain,All<GeneratedImageCard>(group).SingleOrDefault())&&stableDetails.IsExpanded,"unrelated task transition preserves selected main control and open details");Check(stableFocus.IsKeyboardFocused,"unrelated task transition preserves selected action keyboard focus");Check(stableSlots.All(b=>All<Button>(group).Contains(b))&&stableSlots.Select((b,i)=>!(b.Content is Image)||ReferenceEquals(((Image)b.Content).Source,stableThumbs[i])).All(v=>v),"unrelated task transition reuses all existing slots and decoded thumbnails");
            foreach(string theme in new[]{"light","dark"})foreach(int width in new[]{760,390}){ThemeManager.Apply(theme);groupHost.Background=ThemeManager.Surface;groupHost.Width=width;await Task.Delay(40);Capture(groupHost,"group-"+theme+"-"+width+".png");Check(ReferenceEquals(All<Expander>(group).Single().Foreground,Ui.Ink),"image details header uses theme foreground "+theme);Check(All<ScrollViewer>(group).Any(s=>s.Content is StackPanel&&((StackPanel)s.Content).Orientation==(width>=480?Orientation.Vertical:Orientation.Horizontal)),"group responsive rail "+theme+width);}
            Click(All<Button>(group).Single(b=>b.Name=="GeneratedImageGroupSlot"&&(string)b.Tag=="pending-slot"));await Task.Delay(30);Check(All<TextBlock>(group).Any(t=>t.Text=="图片记录不可用"),"unavailable slot remains selectable beside retained success");for(int slot=message.ImageGenerationTaskIds.Count;slot<20;slot++)message.ImageGenerationTaskIds.Add("extra-"+slot);view.Update(message);await Task.Delay(30);Check(All<Button>(group).Count(b=>b.Name=="GeneratedImageGroupSlot")==20,"twenty slots keep fixed ordering and scrolling");Capture(groupHost,"group-20-slots.png");var removedSlot=All<Button>(group).Single(b=>b.Name=="GeneratedImageGroupSlot"&&(string)b.Tag=="group-c");message.ImageGenerationTaskIds.Remove("group-c");view.Update(message);await Task.Delay(30);Check(removedSlot.Content==null&&!All<Button>(group).Contains(removedSlot),"removed slot releases cached thumbnail visual");Click(All<Button>(group).Single(b=>b.Name=="GeneratedImageGroupSlot"&&(string)b.Tag=="group-b"));await Task.Delay(30);groupHost.Content=null;await Task.Delay(30);Check(!All<Button>(group).Any(b=>b.Name=="GeneratedImageGroupSlot"),"unloaded group releases slot cache");groupHost.Content=view;await Task.Delay(40);Check(group.SelectedId=="group-b"&&All<Button>(group).Count(b=>b.Name=="GeneratedImageGroupSlot")==19&&All<GeneratedImageCard>(group).Any(),"reattached group restores slots and selected image after cache release");groupHost.Close();ThemeManager.Apply("light");
        }

        static async Task MotionChecks(string id)
        {
            var host=new Window{Width=280,Height=410,Content=ImageGenerationPendingCard.Create(pet,null,id)};var card=(ImageGenerationPendingCard)host.Content;host.Show();await Task.Delay(40);
            host.Background=ThemeManager.Surface;Capture(host,"motion-card-light.png");ThemeManager.Apply("dark");host.Background=ThemeManager.Surface;Capture(host,"motion-card-dark.png");host.Width=190;await Task.Delay(30);Capture(host,"motion-card-narrow.png");host.Width=280;ThemeManager.Apply("light");host.Background=ThemeManager.Surface;
            string motionState="systemAnimation="+SystemParameters.ClientAreaAnimation+" appMotion="+pet.Settings.ImageGenerationMotionEnabled+" loaded="+card.IsLoaded+" visible="+card.IsVisible+" window="+host.WindowState+" task="+pet.ImageTasks.Get(id).State;Console.WriteLine("WPF pending motion fixture: "+motionState);
            Check(card.IsLoaded&&card.IsVisible&&host.WindowState==WindowState.Normal&&!pet.ImageTasks.Get(id).IsTerminal&&pet.Settings.ImageGenerationMotionEnabled,"native WPF pending fixture is active: "+motionState);
            Check(card.ClockRunning==SystemParameters.ClientAreaAnimation,"native WPF pending clock follows system motion preference: "+motionState);card.MotionEnabled=false;await Task.Delay(40);Check(!card.ClockRunning,"WPF motion disable stops native clock immediately");card.MotionEnabled=true;await Task.Delay(40);Check(card.ClockRunning==SystemParameters.ClientAreaAnimation,"WPF motion enable follows system motion preference");
            host.WindowState=WindowState.Minimized;await Task.Delay(30);Check(!card.ClockRunning,"WPF minimized host stops clock");host.WindowState=WindowState.Normal;await Task.Delay(30);host.Hide();Check(!card.ClockRunning,"WPF hidden host stops clock");host.Show();await Task.Delay(30);Check(card.ClockRunning==SystemParameters.ClientAreaAnimation,"WPF visible host follows system motion preference");
            foreach(string theme in new[]{"light","dark"}) {ThemeManager.Apply(theme);host.Background=ThemeManager.Surface;foreach(double phase in new[]{.16,.46,.76}){var dots=new ImageGenerationDots{Phase=phase};host.Content=dots;await Task.Delay(20);Capture(host,"motion-"+theme+"-"+(int)(phase*100)+".png");}}
            host.Width=190;host.Content=new ImageGenerationDots();await Task.Delay(20);Capture(host,"motion-narrow.png");host.Content=null;Check(!card.ClockRunning,"WPF unloaded card releases clock");host.Close();ThemeManager.Apply("light");
        }
        static async Task<System.Windows.Shapes.Path> WaitForGalleryHeart(DependencyObject page,string id,bool favorite)
        {
            var elapsed=System.Diagnostics.Stopwatch.StartNew();System.Windows.Shapes.Path heart=null;
            while(elapsed.ElapsedMilliseconds<5000)
            {
                var tile=All<ImageGalleryTile>(page).FirstOrDefault(item=>item.Asset.Id==id);
                var button=tile==null?null:All<Button>(tile).FirstOrDefault(item=>item.Name=="GalleryTileFavorite");
                heart=button==null?null:button.Content as System.Windows.Shapes.Path;
                var fill=heart==null?null:heart.Fill as SolidColorBrush;
                if(heart!=null&&heart.IsLoaded&&heart.IsMeasureValid&&heart.IsArrangeValid&&heart.RenderSize.Width>0&&heart.RenderSize.Height>0&&fill!=null&&(fill.Color.A>0)==favorite&&tile.Asset.IsFavorite==favorite)return heart;
                await Task.Delay(20);
            }
            throw new Exception("Gallery heart did not reach an arranged favorite state: favorite="+favorite+" size="+(heart==null?"missing":heart.RenderSize.ToString()));
        }
        static async Task GalleryLayouts(ChatWindow chat,ImageWorkspacePage page)
        {
            Click(Button(page,"ImageGalleryTab"));page.UpdateLayout();var gallerySearch=All<TextBox>(page).Single(t=>t.Name=="ImageGallerySearch");gallerySearch.Focus();await Task.Delay(40);page.UpdateLayout();var caret=gallerySearch.GetRectFromCharacterIndex(0);var placeholder=All<TextBlock>(page).Single(t=>t.Name=="ImageGallerySearchPlaceholder");var placeholderOrigin=placeholder.TranslatePoint(new Point(),gallerySearch);Check(Math.Abs(placeholderOrigin.X-caret.X)<=0.5&&Math.Abs(placeholderOrigin.Y-caret.Y)<=0.5&&placeholder.FontSize==gallerySearch.FontSize,"gallery search caret and placeholder share the same text origin and font size");await CaptureGallery(chat,page,"gallery-search-caret-aligned.png");Click(Button(page,"ImageGalleryFilter"));await Task.Delay(20);Menu(page,"GalleryDateFilter").IsSubmenuOpen=true;await Task.Delay(20);var dateField=MenuItems(Button(page,"ImageGalleryFilter").ContextMenu).Select(m=>m.Header).OfType<TextBox>().Single(t=>t.Name=="GalleryToDate");Button(page,"ImageGalleryFilter").ContextMenu.IsOpen=false;
            var dateStatus=(TextBlock)typeof(ImageWorkspacePage).GetField("galleryCount",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(page);
            dateField.Text="9999-12-31";Check(dateStatus.Text=="日期格式应为 YYYY-MM-DD。","maximum end date is rejected in native WPF event");
            dateField.Text="malformed";Check(dateStatus.Text=="日期格式应为 YYYY-MM-DD。","malformed end date is rejected in native WPF event");
            dateField.Text="2026-10-22";dateField.Text="";Check(dateField.Text=="","normal and empty end dates pass native WPF event");
            int[] heights={480,220,380,180,320,500,240};for(int i=0;i<heights.Length;i++)pet.ImageStore.Save(LayoutPicture(320,heights[i],i),new GeneratedImage{Prompt="Layout sample "+i,Model="UI fixture",Source=i%2==0?ImageGenerationSource.Workspace:ImageGenerationSource.Conversation},true);
            Click(Button(chat,"ImageGalleryTab"));chat.Width=1220;await Task.Delay(90);Click(Button(page,"ImageGalleryFilter"));await Task.Delay(30);Check(Menu(page,"GallerySelectLoaded")!=null&&Menu(page,"GalleryExportSelected")!=null&&Menu(page,"GalleryCleanupOrphans")!=null,"gallery selection export and reference cleanup are available through filter menus");Button(page,"ImageGalleryFilter").ContextMenu.IsOpen=false;await Layout(page,0);var tiles=All<ImageGalleryTile>(page).ToList();Check(tiles.Count==8&&tiles.Select(t=>Math.Round(t.ActualHeight)).Distinct().Count()>2,"masonry previews retain mixed source aspect ratios");Check(tiles.All(t=>All<Image>(t).Count()==1&&All<Button>(t).Count()==2),"gallery displays image and two compact overlay controls without metadata rows");await CaptureGallery(chat,page,"gallery-masonry-light.png");
            await ChooseMenu(page,"GalleryModelChoice","UI fixture");await Task.Delay(70);Check(All<ImageGalleryTile>(page).Count()==7&&All<ImageGalleryTile>(page).All(t=>t.Asset.Model=="UI fixture"),"model submenu filters gallery results");
            await ChooseMenu(page,"GallerySourceChoice","对话");await Task.Delay(70);Check(All<ImageGalleryTile>(page).Count()==3&&All<ImageGalleryTile>(page).All(t=>t.Asset.Source==ImageGenerationSource.Conversation),"source submenu combines with model filter");
            await ChooseMenu(page,"GallerySourceChoice","全部来源");await ChooseMenu(page,"GalleryModelChoice","全部模型");await Task.Delay(70);
            var sort=All<ComboBox>(page).Single(c=>c.Name=="GallerySort");sort.IsDropDownOpen=true;await Task.Delay(20);sort.SelectedIndex=1;sort.IsDropDownOpen=false;await Task.Delay(70);Check(All<ImageGalleryTile>(page).First().Asset.Id==pet.ImageStore.List().Last().Id,"oldest sort dropdown renders oldest saved asset first");sort.SelectedIndex=0;await Task.Delay(60);

            await Layout(page,1);tiles=All<ImageGalleryTile>(page).ToList();Check(tiles.All(t=>Math.Abs(t.ActualWidth-t.ActualHeight)<1),"uniform grid displays equal square previews");Check(tiles.All(t=>All<Image>(t).Single().Stretch==Stretch.UniformToFill),"grid crops only the preview to fill squares");Check(new SettingsStore(Path.Combine(pet.Store.DirectoryPath,"settings.json")).Load().ImageGalleryLayout=="grid","gallery arrangement preference survives settings reload");await CaptureGallery(chat,page,"gallery-grid-light.png");
            ThemeManager.Apply("dark");await Task.Delay(50);await CaptureGallery(chat,page,"gallery-grid-dark.png");await Layout(page,0);await CaptureGallery(chat,page,"gallery-masonry-dark.png");chat.Width=560;await Task.Delay(60);await CaptureGallery(chat,page,"gallery-masonry-narrow.png");tiles=All<ImageGalleryTile>(page).ToList();Check(tiles.All(t=>t.ActualWidth<=page.ActualWidth),"thumbnail layouts stay within narrow gallery width");var toolbar=All<Grid>(page).Single(g=>g.Name=="ImageGalleryToolbar");var controls=new FrameworkElement[]{All<TextBox>(page).Single(t=>t.Name=="ImageGallerySearch"),Button(page,"ImageGalleryFilter"),All<ComboBox>(page).Single(c=>c.Name=="GallerySort"),All<ComboBox>(page).Single(c=>c.Name=="GalleryLayout"),Button(page,"GalleryTrashSelected")};var positions=controls.Select(c=>c.TranslatePoint(new Point(0,0),toolbar)).ToArray();Check(positions.Select(p=>Math.Round(p.Y)).Distinct().Count()==1&&positions.Select(p=>p.X).SequenceEqual(positions.Select(p=>p.X).OrderBy(x=>x))&&controls.All(c=>c.TranslatePoint(new Point(c.ActualWidth,0),page).X<=page.ActualWidth+1),"narrow toolbar keeps search filter sort layout trash in one unclipped row");chat.Width=1000;ThemeManager.Apply("light");
            await ChooseMenu(page,"GalleryMultiSelect");await Task.Delay(80);var tile=All<ImageGalleryTile>(page).First();var select=All<Button>(tile).Single(b=>b.Name=="GalleryTileSelect");Check(select.Focusable&&select.Opacity==1&&(string)select.Content=="√"&&All<System.Windows.Shapes.Path>(tile).Any(p=>p.Name=="GalleryFavoriteHeart"&&p.Width==16&&p.Height==16),"WPF multi-select exposes focusable check and heart glyphs");int previewCount=All<Border>(chat).Count(b=>b.Name=="ChatImagePreviewOverlay");Click(select);await Task.Delay(80);Check(All<TextBlock>(page).Any(t=>t.Text.Contains("已选 1 张"))&&All<Border>(chat).Count(b=>b.Name=="ChatImagePreviewOverlay")==previewCount,"WPF overlay selection does not open details");Check(Button(page,"GalleryTrashSelected").IsEnabled,"selection enables compact toolbar trash action");await CaptureGallery(chat,page,"gallery-selected-light.png");dateField.Text="malformed";Check(!Button(page,"GalleryTrashSelected").IsEnabled,"invalid date clears selection and disables trash immediately");dateField.Text="";await Task.Delay(80);var current=pet.ImageStore.List().First(i=>i.Id==(string)tile.Tag);var emptyHeart=await WaitForGalleryHeart(page,current.Id,false);var heartSize=emptyHeart.RenderSize;Check(((SolidColorBrush)emptyHeart.Fill).Color.A==0,"WPF uncollected image uses an outline heart");Click(All<Button>(All<ImageGalleryTile>(page).First(t=>(string)t.Tag==current.Id)).Single(b=>b.Name=="GalleryTileFavorite"));var filledHeart=await WaitForGalleryHeart(page,current.Id,true);Check(pet.ImageStore.Get(current.Id).IsFavorite&&((SolidColorBrush)filledHeart.Fill).Color.A>0&&filledHeart.RenderSize==heartSize,"WPF favorite overlay fills the heart without changing its rendered size");await ChooseMenu(page,"GalleryFavoritesOnly");await Task.Delay(80);Check(All<ImageGalleryTile>(page).Count()==1&&All<ImageGalleryTile>(page).Single().Asset.Id==current.Id,"favorites menu filters by exact selected image ID");Check(!Button(page,"GalleryTrashSelected").IsEnabled,"filter change clears selection and disables trash");await ChooseMenu(page,"GalleryFavoritesOnly");await Task.Delay(80);pet.ImageStore.MoveToTrash(new[]{current.Id});await ChooseMenu(page,"GalleryTrashFilter");await Task.Delay(100);Check(Menu(page,"GalleryClearTrash").IsEnabled,"trash exposes reference-protected clear action in management menu");await CaptureGallery(chat,page,"gallery-trash-light.png");pet.ImageStore.Restore(new[]{current.Id});await ChooseMenu(page,"GalleryTrashFilter");await Task.Delay(80);
        }
        static async Task PromptLayoutRun()
        {
            string data=Path.Combine("work","prompt-layout-"+Guid.NewGuid().ToString("N"));var cfg=new PetSettings{AutoUpdate=false,GreetingEnabled=false,OnboardingState="completed"};foreach(var key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
            pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(data,"settings.json")),null);var chat=new ChatWindow(pet);chat.Show();chat.ShowImagesPage();await Task.Delay(100);var page=All<ImageWorkspacePage>(chat).Single();var prompt=All<TextBox>(page).Single(x=>x.Name=="ImagePrompt");var hint=((Grid)prompt.Parent).Children.OfType<TextBlock>().Single();
            foreach(string theme in new[]{"light","dark"}){ThemeManager.Apply(theme);Button(chat,"ShellImages").Focus();await Task.Delay(50);var surface=(Border)prompt.Template.FindName("surface",prompt);var unfocused=((SolidColorBrush)surface.Background).Color;Check(unfocused.A>0,"prompt background remains visible without focus "+theme);prompt.Focus();await Task.Delay(50);var focused=((SolidColorBrush)surface.Background).Color;Check(unfocused==focused,"prompt background stays consistent on focus "+theme);var caret=prompt.GetRectFromCharacterIndex(0);var origin=hint.TranslatePoint(new Point(),prompt);Check(!caret.IsEmpty&&Math.Abs(origin.X-caret.X)<=.5&&Math.Abs(origin.Y-caret.Y)<=.5&&hint.FontSize==prompt.FontSize,"prompt placeholder aligns with insertion point "+theme);prompt.Text="test";Check(hint.Visibility==Visibility.Collapsed,"typing hides prompt placeholder "+theme);prompt.Text="";Check(hint.Visibility==Visibility.Visible,"clearing restores prompt placeholder "+theme);}
            chat.Close();pet.Close();pet=null;
        }
        static async Task NativePromptRun()
        {
            root=Path.GetFullPath(Path.Combine("work","image-native-"+Guid.NewGuid().ToString("N")));Directory.CreateDirectory(root);var cfg=new PetSettings{AutoUpdate=false,GreetingEnabled=false,OnboardingState="completed"};foreach(var key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(root,"settings.json")),null);var chat=new ChatWindow(pet){Width=1100,Height=780,Topmost=true};PointerPosition original;if(!GetCursorPos(out original))throw new Exception("cannot read native cursor position");
            try{chat.Show();chat.ShowImagesPage();chat.Activate();await Task.Delay(250);var page=All<ImageWorkspacePage>(chat).Single();var prompt=All<TextBox>(page).Single(x=>x.Name=="ImagePrompt");var hint=All<TextBlock>(page).Single(x=>x.Name=="ImagePromptPlaceholder");int events=0;prompt.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,new System.Windows.Input.MouseButtonEventHandler(delegate{events++;}),true);Button(chat,"ShellImages").Focus();await Task.Delay(100);Capture(chat,"prompt-unfocused.png");var target=prompt.PointToScreen(new Point(25,15));var hwnd=new System.Windows.Interop.WindowInteropHelper(chat).Handle;int failures=0;for(int attempt=0;attempt<8;attempt++){Button(chat,"ShellImages").Focus();await Task.Delay(100);if(!SetCursorPos((int)target.X,(int)target.Y))throw new Exception("native pointer denied: "+System.Runtime.InteropServices.Marshal.GetLastWin32Error());await Task.Delay(100);PointerPosition actual;GetCursorPos(out actual);var hit=WindowFromPoint(actual);var foreground=GetForegroundWindow();int before=events;mouse_event(2,0,0,0,UIntPtr.Zero);mouse_event(4,0,0,0,UIntPtr.Zero);await Task.Delay(200);bool ok=prompt.IsKeyboardFocused;if(!ok)failures++;Console.WriteLine("attempt="+attempt+" hwnd="+hwnd+" foreground="+foreground+" hit="+hit+" target="+target+" cursor="+actual.X+","+actual.Y+" isMouseOver="+prompt.IsMouseOver+" events="+(events-before)+" focus="+ok+" active="+chat.IsActive);}Check(failures==0,"actual repeated mouse clicks focus image prompt");var caret=prompt.GetRectFromCharacterIndex(0);var origin=hint.TranslatePoint(new Point(),prompt);Check(!caret.IsEmpty&&Math.Abs(origin.X-caret.X)<=.5&&Math.Abs(origin.Y-caret.Y)<=.5,"actual focused caret aligns with placeholder");Capture(chat,"prompt-focused.png");Console.WriteLine("Native prompt captures: "+root);}
            finally{chat.Close();pet.Close();pet=null;SetCursorPos(original.X,original.Y);}
        }
        [STAThread]public static int Main(string[] args){app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};int code=1;app.Dispatcher.BeginInvoke(new Action(async delegate{try{if(args.Contains("--model-settings-only")||args.Contains("--settings-row-test"))await SettingsOnly();else if(args.Contains("--native-prompt"))await NativePromptRun();else if(args.Contains("--prompt-only"))await PromptLayoutRun();else if(args.Contains("--toolbar-text-only"))await ToolbarTextRun();else await Run(args.Length==1?args[0]:null);code=0;}catch(Exception e){Console.Error.WriteLine(e);}finally{foreach(var window in app.Windows.OfType<Window>().ToArray())window.Close();app.Shutdown();}}));app.Run();return code;}
    }
}
