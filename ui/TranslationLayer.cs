using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace QingFrame
{
    //整组选区译文共用一次撤销。静态绘图可直接用于复制和保存。
    sealed class TranslationLayer
    {
        readonly DrawingGroup finished=new DrawingGroup();
        DrawingGroup motion;
        public readonly string Notice;
        public bool Visible=true;

        //把识别到的原图坐标转换为屏幕坐标，按文字块大小排版。
        public TranslationLayer(List<ScreenText> lines,Dictionary<string,string> translated,Rect area,string notice)
        {
            Notice=notice;
            var face=new Typeface(Ui.Font,FontStyles.Normal,FontWeights.Medium,FontStretches.Normal);
            foreach(var line in lines)
            {
                if(!translated.TryGetValue(line.Text,out string value)||value==line.Text)continue;
                var bounds=line.Bounds;
                bounds.Offset(area.X,area.Y);
                bounds.Inflate(1,1);
                bounds.Intersect(area);
                if(bounds.IsEmpty||bounds.Width<=1||bounds.Height<=1)continue;
                var bg=line.Background;
                var ink=bg.R*299+bg.G*587+bg.B*114>143000?Ui.Ink:Brushes.White;
                //按字形高度排版，避免字体行距把短菜单里的汉字再次压小。
                var text=new FormattedText(value,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                    face,Math.Max(12,Math.Round(line.Bounds.Height*.9)),ink,1);
                double left=Math.Max(bounds.Left,Math.Round(area.X+line.Bounds.Left));
                double width=Math.Min(area.Right,bounds.Right+line.ExtraWidth)-left;
                double factor=Math.Min(1,Math.Min(bounds.Height/Math.Max(1,text.Extent),width/Math.Max(1,text.Width)));
                double top=Math.Round(bounds.Top+(bounds.Height-text.Height*factor)/2);
                var row=new DrawingGroup();
                using(var dc=row.Open())
                {
                    dc.DrawRectangle(new SolidColorBrush(bg),null,bounds);
                    dc.PushTransform(new MatrixTransform(factor,0,0,factor,left,top));
                    dc.DrawText(text,new Point());
                    dc.Pop();
                }
                finished.Children.Add(row);
            }
            if(finished.Children.Count==0)throw new InvalidOperationException("没有需要替换的文字，已保留原图。");
            finished.ClipGeometry=new RectangleGeometry(area);
            finished.Freeze();
        }

        //按阅读顺序轻微上移并淡入，最多十二组动画，结束后不再刷新。
        public void Reveal(Action refresh)
        {
            if(!SystemParameters.ClientAreaAnimation)return;
            var group=new DrawingGroup{ClipGeometry=finished.ClipGeometry};
            motion=group;
            int step=(finished.Children.Count+11)/12;
            for(int i=0;i<finished.Children.Count;i+=step)
            {
                var rise=new TranslateTransform();
                var batch=new DrawingGroup{Opacity=0,Transform=rise};
                for(int j=i;j<Math.Min(i+step,finished.Children.Count);j++)
                    batch.Children.Add(finished.Children[j]);
                var delay=TimeSpan.FromMilliseconds(18*(i/step));
                var span=TimeSpan.FromMilliseconds(195);
                var fade=new DoubleAnimation(0,1,span){BeginTime=delay};
                var move=new DoubleAnimation(4,0,span){BeginTime=delay,EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
                if(i+step>=finished.Children.Count)fade.Completed+=(s,e)=>{
                    if(motion==group){motion=null;refresh();}
                };
                rise.BeginAnimation(TranslateTransform.YProperty,move);
                batch.BeginAnimation(DrawingGroup.OpacityProperty,fade);
                group.Children.Add(batch);
            }
        }

        //动效期间导出仍使用每一行的最终位置和完整不透明度。
        public void Draw(DrawingContext dc,bool exporting)
        {
            if(Visible)dc.DrawDrawing(exporting?finished:motion??finished);
        }
    }
}
