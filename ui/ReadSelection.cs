using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace QingFrame
{
    //识别和翻译共享当前选区的文字与坐标，关闭截图后全部释放。
    sealed partial class Picker
    {
        Button translate;
        DrawingGroup waiting;
        Rect previousSelection;
        CancellationTokenSource reading;
        List<ScreenText> recognized;
        TranslationLayer Layer=>marks.FirstOrDefault(m=>m.Translation!=null)?.Translation;
        string translationIssue;
        string TranslationNotice=>translationIssue??Layer?.Notice;

        //提取原文直接复制，翻译按钮在有译文时负责对照原图。
        void AddTextActions(StackPanel row)
        {
            var extract=Ui.Button("提取文字",()=>ReadSelection(true),"scan",false,"本机识别并复制原文  Ctrl+Shift+C");
            translate=Ui.Button("翻译",()=>ReadSelection(false,retranslate:Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)),"translate");
            extract.Margin=new Thickness(4,0,4,0);
            translate.Margin=new Thickness(0,0,4,0);
            translate.Background=Ui.Mint;
            translate.MinWidth=76;
            row.Children.Add(extract);
            row.Children.Add(translate);
            Closed+=(s,e)=>reading?.Cancel();
        }

        //框选移动后丢弃旧坐标，不把上次返回的译文贴到新选区。
        void SelectionChanged()
        {
            recognized=null;
            translationIssue=null;
            marks.RemoveAll(m=>m.Translation!=null);
            if(undone.Any(m=>m.Translation!=null))undone.Clear();
            History();
            if(TranslationConfig.AutoEnabled)ReadSelection(false,true);
        }

        //按钮宽度固定，状态变化时工具栏不会偏移。
        void UpdateTextActions(string status=null)
        {
            var layer=Layer;
            string label=status??(layer==null?(translationIssue==null?"翻译":"重译"):layer.Visible?"原文":"译文");
            var caption=Ui.Label(label,12,Ui.Accent,true);
            caption.Margin=new Thickness(4,0,0,0);
            translate.Padding=new Thickness(6,0,6,0);
            translate.Content=Ui.Row(Ui.Icon(status==null?"translate":"close",Ui.Accent),caption);
            translate.ToolTip=status==null?"翻译或对照原文  Ctrl+T\n重新翻译  Shift+单击 或 Ctrl+Shift+T":"取消  Esc";
            screenshotCopy.IsEnabled=screenshotSave.IsEnabled=reading==null;
            if(locked)ArrangeTools();
        }

        //等待接口时只让一个绘图层改变透明度，无需反复重绘整张截图。
        void Highlight(List<ScreenText> lines,Rect selection)
        {
            if(!SystemParameters.ClientAreaAnimation)return;
            waiting=new DrawingGroup();
            using(var dc=waiting.Open())
                foreach(var line in lines)
                {
                    var rect=line.Bounds;
                    rect.Offset(selection.X,selection.Y);
                    dc.DrawRoundedRectangle(Ui.Mint,null,rect,2,2);
                }
            waiting.BeginAnimation(DrawingGroup.OpacityProperty,new DoubleAnimation(.06,.32,TimeSpan.FromMilliseconds(580)){
                AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever
            });
            canvas.InvalidateVisual();
        }

        //取消只影响正在处理的选区，旧任务完成时不会覆盖新任务。
        bool CancelReading()
        {
            var job=reading;
            if(job==null)return false;
            FinishReading();
            job.Cancel();
            return true;
        }

        //移除等待动画并恢复复制和保存。
        void FinishReading()
        {
            reading=null;
            if(waiting!=null)
            {
                waiting.BeginAnimation(DrawingGroup.OpacityProperty,null);
                waiting=null;
                canvas.InvalidateVisual();
            }
            UpdateTextActions();
        }

        //切换译文无需再次调用接口。
        bool ToggleTranslation()
        {
            var layer=Layer;
            if(layer==null)
            {
                if(undone.Count==0||undone.Peek().Translation==null)return false;
                Redo();
                layer=Layer;
                layer.Visible=true;
            }
            else layer.Visible=!layer.Visible;
            if(layer.Visible)layer.Reveal(canvas.InvalidateVisual);
            canvas.InvalidateVisual();
            UpdateTextActions();
            return true;
        }

        //只有用户明确触发或主动开启自动翻译，才会请求接口。
        async void ReadSelection(bool copy,bool automatic=false,bool retranslate=false)
        {
            if(!locked||dragging)return;
            if(CancelReading()&&!copy)return;
            CommitText();
            if(!copy&&!retranslate&&ToggleTranslation())return;
            translationIssue=null;
            var selection=box.Rect;
            using(var job=new CancellationTokenSource())
            {
                reading=job;
                var cancel=job.Token;
                try
                {
                    UpdateTextActions("识别中");
                    if(automatic)await Task.Delay(350,cancel);
                    TranslationConfig config=null;
                    if(!copy)
                    {
                        config=TranslationConfig.Load();
                        if(config==null)
                        {
                            var settings=new TranslationSettings(this);
                            if(settings.ShowDialog()!=true||settings.Config==null)return;
                            config=settings.Config;
                            recognized=null;
                        }
                    }
                    if(recognized==null)
                    {
                        var frame=RenderSelection(true);
                        frame.Freeze();
                        string language=TranslationConfig.Language;
                        var detected=await Task.Run(()=>ScreenText.Recognize(frame,language,cancel),cancel);
                        cancel.ThrowIfCancellationRequested();
                        recognized=detected;
                    }
                    var lines=recognized;
                    if(copy)
                    {
                        Clipboard.SetText(ScreenText.CopyText(lines));
                        Close();
                        return;
                    }
                    UpdateTextActions(retranslate?"重译中":"翻译中");
                    Highlight(lines,selection);
                    var status=new Progress<string>(s=>{if(reading==job)UpdateTextActions(s);});
                    var text=lines.Where(l=>l.CanTranslate).Select(l=>l.Text);
                    var result=await Task.Run(()=>TranslationApi.Translate(config,text,status,cancel),cancel);
                    cancel.ThrowIfCancellationRequested();
                    if(result.Notice!=null&&Layer!=null&&Layer.Notice==null)
                    {
                        translationIssue="重译不完整，已保留上次译文";
                        return;
                    }
                    if(!result.Items.Any(pair=>pair.Key!=pair.Value))
                    {
                        translationIssue=result.Notice??"译文与原文相同";
                        return;
                    }
                    var layer=await Task.Run(()=>new TranslationLayer(lines,result.Items,selection,result.Notice),cancel);
                    cancel.ThrowIfCancellationRequested();
                    layer.Reveal(canvas.InvalidateVisual);
                    //新译文就绪后才原位替换，取消或请求失败时保留旧图层和标注顺序。
                    var currentTranslation=marks.FirstOrDefault(m=>m.Translation!=null);
                    if(currentTranslation==null)AddMark(new Mark{Translation=layer});
                    else currentTranslation.Translation=layer;
                }
                catch(OperationCanceledException)
                {
                    if(!cancel.IsCancellationRequested)ProblemReading("翻译超时，请检查网络或缩小选区。");
                }
                catch(Exception e)
                {
                    if(cancel.IsCancellationRequested)return;
                    string reason=e is HttpRequestException?"无法连接翻译服务，请检查地址和网络。":
                        e is CryptographicException?"无法读取密钥，请在托盘设置中重新配置。":
                        e is InvalidDataException||e is ArgumentException||e is InvalidOperationException?e.Message:
                        $"无法处理选区（0x{e.HResult:X8}）。请检查系统识别语言和剪贴板。";
                    ProblemReading(reason);
                }
                finally
                {
                    if(reading==job)FinishReading();
                }
            }
        }

        //失败时保留原始选区和用户标注。
        void ProblemReading(string reason)
        {
            MessageBox.Show(this,reason,"清帧 · 文字识别与翻译",MessageBoxButton.OK,MessageBoxImage.Information);
        }
    }
}
