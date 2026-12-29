using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.AI.MachineLearning;

namespace QingFrame
{
    //通过系统的 Windows ML 在本机执行 PP-OCR，模型只在截图进程内按需加载。
    sealed class OcrModel : IDisposable
    {
        //整块读取输出，避免逐个概率值跨 COM 调用。
        [ComImport,Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMemoryBufferByteAccess
        {
            //取得当前引用有效期内的连续内存。
            void GetBuffer(out IntPtr data,out uint capacity);
        }

        readonly LearningModelSession session;
        readonly string input,output;
        public readonly string[] Alphabet;

        //识别字典随模型一起发布，首位留给空白标记，最后一位为空格。
        public OcrModel(string kind)
        {
            var file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ch_PP-OCRv4_"+kind+"_infer.onnx");
            if(!File.Exists(file))throw new InvalidDataException("缺少本地文字识别模型，请重新解压完整的清帧安装包。");
            using(var model=LearningModel.LoadFromFilePath(file))
            {
                input=model.InputFeatures[0].Name;
                output=model.OutputFeatures[0].Name;
                if(kind=="rec")Alphabet=("\n"+model.Metadata["character"]+"\n ").Split('\n');
                session=new LearningModelSession(model);
            }
        }

        //按模型要求将屏幕图像转换为三个归一化的 BGR 色彩平面。
        public float[] Run(BitmapSource source,int width,int height)
        {
            var frame=new TransformedBitmap(source,new ScaleTransform(width/(double)source.PixelWidth,height/(double)source.PixelHeight));
            int count=width*height;
            var pixels=new byte[count*4];
            frame.CopyPixels(pixels,width*4,0);
            var data=new float[count*3];
            for(int i=0;i<count;i++)
            {
                data[i]=pixels[4*i]/127.5f-1;
                data[i+count]=pixels[4*i+1]/127.5f-1;
                data[i+2*count]=pixels[4*i+2]/127.5f-1;
            }
            var binding=new LearningModelBinding(session);
            using(var image=TensorFloat.CreateFromArray(new long[]{1,3,height,width},data))
            {
                binding.Bind(input,image);
                var result=session.Evaluate(binding,"");
                using(var scores=(TensorFloat)result.Outputs[output])
                using(var memory=scores.CreateReference())
                {
                    int length=1;
                    foreach(long dim in scores.Shape)length=checked(length*(int)dim);
                    ((IMemoryBufferByteAccess)memory).GetBuffer(out var port,out var bytes);
                    if(length*sizeof(float)>bytes)throw new InvalidDataException("本地文字识别模型输出不完整。");
                    var values=new float[length];
                    Marshal.Copy(port,values,0,values.Length);
                    return values;
                }
            }
        }

        //释放模型会话和底层推理缓冲。
        public void Dispose()=>session.Dispose();
    }
}
