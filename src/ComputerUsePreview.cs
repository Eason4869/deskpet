using System;

namespace Dafeiyu
{
    internal sealed class ComputerUsePreviewSnapshot
    {
        internal readonly string Name;
        internal readonly int Width,Height;
        internal readonly byte[] Bytes;
        internal ComputerUsePreviewSnapshot(string name,int width,int height,byte[] bytes)
        {Name=name;Width=width;Height=height;Bytes=bytes;}
    }

    internal static class ComputerUsePreview
    {
        static readonly object gate=new object();
        static ComputerUsePreviewSnapshot current;
        internal static event Action Changed;
        internal static ComputerUsePreviewSnapshot Current {get{lock(gate)return current;}}
        internal static void Publish(AgentImageInspection image)
        {
            if(image==null)return;
            var next=new ComputerUsePreviewSnapshot(image.Name,image.Width,image.Height,image.Bytes);
            lock(gate)current=next;
            var handler=Changed;if(handler!=null)handler();
        }
        internal static void Clear()
        {
            lock(gate)current=null;
            var handler=Changed;if(handler!=null)handler();
        }
    }
}
