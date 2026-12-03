using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dafeiyu
{
    // Offline vector paths; attribution is in docs/sources.md.
    public static class ProviderLogo
    {
        static readonly Dictionary<string,ImageSource> images=new Dictionary<string,ImageSource>();
        static Dictionary<string,object> artwork;
        public static FrameworkElement Create(string address,string name,double size=24,string brand=null)
        {
            brand=brand ?? ProviderIdentity.Brand(address);if(brand=="custom"||brand.Length==0)return Custom(size,name);
            if(brand=="system")return new TextBlock{Name="ProviderLogo_system",Text="\uE767",FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=size*.8,Width=size,Height=size,Foreground=Ui.Blue,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,ToolTip=name};
            if(brand.Length>0)
            {
                ImageSource source;
                if(!images.TryGetValue(brand,out source))
                {
                    if(artwork==null)using(var reader=new StreamReader(typeof(ProviderLogo).Assembly.GetManifestResourceStream("Dafeiyu.ProviderLogos")))artwork=(Dictionary<string,object>)((Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(reader.ReadToEnd()))["icons"];
                    string iconKey=brand=="codex"?"openai":brand;object rawIcon;
                    if(!artwork.TryGetValue(iconKey,out rawIcon))return Custom(size,name);
                    var group=new DrawingGroup();var icon=(Dictionary<string,object>)rawIcon;
                    if(icon.ContainsKey("bitmap")){
                        using(var data=new MemoryStream(Convert.FromBase64String((string)icon["bitmap"]))){
                            var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=data;bitmap.EndInit();bitmap.Freeze();source=bitmap;
                        }
                        images[brand]=source;
                        return Mark(source,brand,size,name);
                    }
                    group.Children.Add(new GeometryDrawing(Brushes.Transparent,null,new RectangleGeometry(new Rect(0,0,24,24))));
                    foreach(var raw in (object[])icon["paths"])
                    {
                        var path=(Dictionary<string,object>)raw;var geometry=Geometry.Parse(((bool)path["evenOdd"]?"F0 ":"F1 ")+(string)path["data"]);geometry.Freeze();
                        var fill=path.ContainsKey("fill")?Ui.FixedBrush((string)path["fill"]):Color(brand);
                        group.Children.Add(new GeometryDrawing(fill,null,geometry));
                    }
                    group.Freeze();source=new DrawingImage(group);source.Freeze();images[brand]=source;
                }
                return Mark(source,brand,size,name);
            }
            string label=String.IsNullOrWhiteSpace(name)?"＋":System.Globalization.StringInfo.GetNextTextElement(name.Trim()).ToUpperInvariant();
            return new Border{Name="ProviderLogo_custom",Width=size,Height=size,CornerRadius=new CornerRadius(6),Background=Ui.Pale,Child=new TextBlock{Text=label,Foreground=Ui.Blue,FontSize=size*.48,FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
        }
        static FrameworkElement Mark(ImageSource source,string brand,double size,string name)
        {
            var image=new Image{Name="ProviderLogo_"+brand,Source=source,Width=size*.82,Height=size*.82,Stretch=Stretch.Uniform};
            return new Border{Width=size,Height=size,Background=Brushes.White,CornerRadius=new CornerRadius(6),Child=image,ToolTip=name,VerticalAlignment=VerticalAlignment.Center};
        }
        static FrameworkElement Custom(double size,string name)
        {
            var group=new DrawingGroup();var pen=new Pen(Ui.FixedBrush("#385FE6"),1.7){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            using(var draw=group.Open()){
                draw.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,24,24));
                draw.DrawRoundedRectangle(null,pen,new Rect(4,3,16,7),2.2,2.2);
                draw.DrawRoundedRectangle(null,pen,new Rect(4,14,16,7),2.2,2.2);
                draw.DrawLine(pen,new Point(12,10),new Point(12,14));
                draw.DrawEllipse(pen.Brush,null,new Point(8,6.5),.9,.9);
                draw.DrawEllipse(pen.Brush,null,new Point(8,17.5),.9,.9);
                draw.DrawLine(pen,new Point(13,6.5),new Point(16,6.5));
                draw.DrawLine(pen,new Point(13,17.5),new Point(16,17.5));
            }
            group.Freeze();var source=new DrawingImage(group);source.Freeze();
            return new Image{Name="ProviderLogo_custom",Source=source,Width=size,Height=size,Stretch=Stretch.Uniform,ToolTip=name,VerticalAlignment=VerticalAlignment.Center};
        }
        static Brush Color(string brand)
        {
            switch(brand){case "openai":return Ui.FixedBrush("#16836B");case "anthropic":return Ui.FixedBrush("#A86C53");case "deepseek":return Ui.FixedBrush("#4D6BFE");case "gemini":return Ui.FixedBrush("#4285F4");case "xiaomimimo":return Brushes.Black;case "minimax":return Ui.FixedBrush("#EF4768");case "moonshot":return Ui.FixedBrush("#111827");case "qwen":return Ui.FixedBrush("#615CED");case "zhipu":return Ui.FixedBrush("#3B62F6");case "doubao":return Ui.FixedBrush("#4A72F5");default:return Ui.FixedBrush("#203754");}
        }
    }
}
