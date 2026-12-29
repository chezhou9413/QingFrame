using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace QingFrame
{
    //桌面工具统一使用小尺寸控件和自绘线条图标。
    static class Ui
    {
        public static readonly Brush Ink = ColorOf("#1C302D"), Sub = ColorOf("#647573"),
            Paper = ColorOf("#FDFEFD"), Fill = ColorOf("#EFF3F2"), Line = ColorOf("#DBE4E1"),
            Accent = ColorOf("#106858"), Mint = ColorOf("#DCF3E9"), Red = ColorOf("#C64F44");
        public static readonly FontFamily Font = new FontFamily("Microsoft YaHei UI");

        //冻结颜色资源，批注和按钮可复用画刷。
        public static SolidColorBrush ColorOf(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        //生成单行界面文本。
        public static TextBlock Label(string text, double size = 13, Brush color = null, bool bold = false)
        {
            return new TextBlock { Text = text, Foreground = color ?? Ink, FontSize = size,
                FontFamily = Font, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        }

        //控件按内容宽度排列。
        public static StackPanel Row(params UIElement[] elements)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var child in elements) row.Children.Add(child);
            return row;
        }

        //图标使用统一的 20 像素坐标系。
        public static Viewbox Icon(string code, Brush color = null, int size = 17)
        {
            string path;
            switch (code)
            {
                case "close": path="M5,5 L15,15 M5,15 L15,5"; break;
                case "minimize": path="M4,10 H16"; break;
                case "video": path="M2,5 H12 V15 H2 Z M12,9 L18,5 V15 L12,11"; break;
                case "play": path="M5,3 L16,10 5,17 Z"; break;
                case "pause": path="M6,4 V16 M14,4 V16"; break;
                case "copy": path="M7,7 H17 V17 H7 Z M3,13 V3 H13"; break;
                case "save": path="M10,2 V13 M6,9 L10,13 14,9 M3,13 V17 H17 V13"; break;
                case "expand": path="M12,3 H17 V8 M17,3 L11,9 M8,17 H3 V12 M3,17 L9,11"; break;
                case "crop": path="M5,1 V15 H19 M1,5 H15 V19"; break;
                case "check": path="M3,10 L8,15 17,5"; break;
                case "rect": path="M2,4 H18 V16 H2 Z"; break;
                case "oval": path="M2,10 A8,6 0 1 0 18,10 A8,6 0 1 0 2,10"; break;
                case "arrow": path="M3,17 L17,3 M7,3 H17 V13"; break;
                case "pen": path="M3,17 L4,12 14,2 18,6 8,16 Z M11,5 L15,9"; break;
                case "text": path="M3,7 V4 H17 V7 M10,4 V16 M7,16 H13"; break;
                case "translate": path="M2,5 H12 M7,2 V5 M10,5 Q9,11 2,14 M4,8 Q6,11 10,12 M10,18 L14,8 L18,18 M12,15 H16"; break;
                case "scan": path="M2,7 V3 H6 M14,3 H18 V7 M2,13 V17 H6 M14,17 H18 V13 M6,7 H14 M6,10 H14 M6,13 H11"; break;
                case "blur": path="M2,2 H8 V8 H2 Z M12,2 H18 V8 H12 Z M2,12 H8 V18 H2 Z M12,12 H18 V18 H12 Z"; break;
                case "undo": path="M7,4 L2,9 7,14 M2,9 H11 Q17,9 17,16"; break;
                case "redo": path="M13,4 L18,9 13,14 M18,9 H9 Q3,9 3,16"; break;
                case "mic": path="M7,5 A3,3 0 0 1 13,5 V9 A3,3 0 0 1 7,9 Z M4,9 A6,6 0 0 0 16,9 M10,15 V18"; break;
                case "sound": path="M2,7 H5 L10,3 V17 L5,13 H2 Z M13,7 Q16,10 13,13 M16,4 Q21,10 16,16"; break;
                case "muted": path="M2,7 H5 L10,3 V17 L5,13 H2 Z M13,8 L18,13 M13,13 L18,8"; break;
                case "gear": path="M3,10 A7,7 0 1 0 17,10 A7,7 0 1 0 3,10 M7,10 A3,3 0 1 0 13,10 A3,3 0 1 0 7,10"; break;
                case "reset": path="M3,8 A7,7 0 1 1 4,14 M3,3 V8 H8"; break;
                default: throw new ArgumentException(code);
            }
            var ink = new Path { Data = Geometry.Parse(path), Stroke = color ?? Ink, StrokeThickness = 1.65,
                StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round, StrokeLineJoin=PenLineJoin.Round };
            var canvas = new Canvas { Width=20, Height=20 };
            canvas.Children.Add(ink);
            return new Viewbox { Child=canvas, Width=size, Height=size, VerticalAlignment=VerticalAlignment.Center };
        }

        //使用无边框模板，保留键盘焦点与工具提示。
        public static Button Button(string title, Action hit, string icon = null, bool main = false, string tip = null)
        {
            var fg = main ? Brushes.White : Ink;
            var body = Row();
            if (icon != null) body.Children.Add(Icon(icon, fg));
            if (title.Length != 0)
            {
                var text = Label(title, 12.5, fg, main);
                if (icon != null) text.Margin = new Thickness(5,0,0,0);
                body.Children.Add(text);
            }
            var b = new Button { Content=body, Background=main?Accent:Fill, BorderBrush=Brushes.Transparent,
                Height=34, MinWidth=34, Padding=new Thickness(title.Length==0 ? 5 : 11,0, title.Length==0 ? 5 : 11,0),
                ToolTip=tip, Cursor=Cursors.Hand, RenderTransformOrigin=new Point(.5,.5), RenderTransform=new ScaleTransform() };
            var outer = new FrameworkElementFactory(typeof(Border));
            outer.SetValue(Border.CornerRadiusProperty,new CornerRadius(8));
            outer.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            outer.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
            outer.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
            outer.SetValue(Border.BorderThicknessProperty,new Thickness(1));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            outer.AppendChild(cp);
            b.Template = new ControlTemplate(typeof(Button)) { VisualTree=outer };
            b.Click += (s,e)=>hit();
            b.MouseEnter += (s,e)=>b.Opacity=.83;
            b.MouseLeave += (s,e)=>{b.Opacity=b.IsEnabled?1:.4; Press(b,1);};
            b.IsEnabledChanged += (s,e)=>b.Opacity=b.IsEnabled?1:.4;
            b.PreviewMouseLeftButtonDown += (s,e)=>Press(b,.95);
            b.PreviewMouseLeftButtonUp += (s,e)=>Press(b,1);
            return b;
        }

        //按压反馈只改变渲染比例。
        static void Press(Button b, double value)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            var target=(ScaleTransform)b.RenderTransform;
            var animation=new DoubleAnimation(value, TimeSpan.FromMilliseconds(85));
            target.BeginAnimation(ScaleTransform.ScaleXProperty,animation);
            target.BeginAnimation(ScaleTransform.ScaleYProperty,animation);
        }

        //按系统动效偏好淡入操作区域。
        public static void Fade(UIElement element)
        {
            if (SystemParameters.ClientAreaAnimation)
                element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(150)){FillBehavior=FillBehavior.Stop});
        }

        //圆角分组表面。
        public static Border Box(UIElement content, int pad=8, int radius=12)
        {
            return new Border { Background=Paper, BorderBrush=Line, BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(radius), Padding=new Thickness(pad), Child=content };
        }

        //标题与右侧操作分居两端。
        public static Grid Ends(UIElement left, UIElement right, int height)
        {
            var grid=new Grid{Height=height};
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            Grid.SetColumn(right,1);
            grid.Children.Add(left);
            grid.Children.Add(right);
            return grid;
        }
    }
}
