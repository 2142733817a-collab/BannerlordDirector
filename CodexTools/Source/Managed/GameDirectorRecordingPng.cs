using System;
using System.IO;
using System.Text;

namespace BannerlordAnimationRender
{
    internal static class GameDirectorRecordingPng
    {
        private static readonly byte[] Signature = {137,80,78,71,13,10,26,10};
        private static readonly byte[] End = {0,0,0,0,73,69,78,68,174,66,96,130};
        internal static string NativeFile(string directory,int sequence)
        {
            if(sequence<0 || sequence>99999999)throw new IOException("当前镜头的帧序号已超出限制。");
            string path=Path.Combine(directory,"frame_"+sequence.ToString("D8")+".png");
            if(Encoding.UTF8.GetByteCount(path)>240)throw new IOException("原生纹理导出的 UTF-8 路径过长，请选择更短的视频目录。");
            return path;
        }
        internal static void CleanupClosedFrames(string directory)
        {
            if(string.IsNullOrEmpty(directory))return;
            try
            {
                if(!Directory.Exists(directory)||(File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)return;
                foreach(string path in Directory.GetFiles(directory,"frame_????????.png",SearchOption.TopDirectoryOnly))
                {
                    string name=Path.GetFileName(path);bool own=name.Length==18&&name.StartsWith("frame_",StringComparison.Ordinal)&&name.EndsWith(".png",StringComparison.Ordinal);
                    for(int i=6;own&&i<14;i++)own=name[i]>='0'&&name[i]<='9';
                    if(!own||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)continue;
                    try { using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None,4096,FileOptions.DeleteOnClose)) { } }
                    catch(IOException) { /* An active native writer or encoder keeps its file. */ }
                    catch(UnauthorizedAccessException) { }
                }
            }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
        }
        internal static bool IsReady(string path, int width, int height)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    if (stream.Length < 57) return false;
                    if (stream.Length > Maximum(width,height)) throw new IOException("原生 PNG 帧超出安全大小限制。");
                    var header = new byte[24]; if (stream.Read(header,0,header.Length) != header.Length) return false;
                    var end = new byte[12]; stream.Seek(-12,SeekOrigin.End); if (stream.Read(end,0,end.Length) != end.Length) return false;
                    CheckHeader(header,width,height); for(int i=0;i<End.Length;i++) if(end[i]!=End[i]) return false;
                    return true;
                }
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            catch (IOException) { return false; }
        }
        internal static byte[] ReadComplete(string path,int width,int height)
        {
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                if(stream.Length<57 || stream.Length>Maximum(width,height)) throw new IOException("原生 PNG 帧大小无效。");
                var bytes=new byte[(int)stream.Length];int offset=0;while(offset<bytes.Length){int read=stream.Read(bytes,offset,bytes.Length-offset);if(read==0)throw new EndOfStreamException("原生 PNG 帧不完整。");offset+=read;}Validate(bytes,width,height);return bytes;
            }
        }
        internal static void Validate(byte[] bytes,int width,int height)
        {
            if(bytes==null || bytes.Length<57 || bytes.Length>Maximum(width,height))throw new IOException("PNG 帧大小无效。");
            CheckHeader(bytes,width,height);
            for(int i=0;i<End.Length;i++) if(bytes[bytes.Length-End.Length+i]!=End[i])throw new IOException("PNG 帧尚未写完。");
        }
        private static void CheckHeader(byte[] bytes,int width,int height)
        {
            for(int i=0;i<Signature.Length;i++)if(bytes[i]!=Signature[i])throw new IOException("原生输出不是 PNG 图片。");
            if(bytes[12]!=73||bytes[13]!=72||bytes[14]!=68||bytes[15]!=82||Number(bytes,16)!=width||Number(bytes,20)!=height)throw new IOException("原生 PNG 帧分辨率与镜头配置不同。");
        }
        private static uint Number(byte[] bytes,int index){return ((uint)bytes[index]<<24)|((uint)bytes[index+1]<<16)|((uint)bytes[index+2]<<8)|bytes[index+3];}
        private static long Maximum(int width,int height){return (long)width*height*8+1048576;}
    }
}
