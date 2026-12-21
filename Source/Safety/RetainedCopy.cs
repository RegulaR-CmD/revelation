using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Security.Cryptography;
#if PACKAGED
using static Revelation.Native;
#else
using static Native;
#endif

#if PACKAGED
namespace Revelation;
#endif

// Открытая для чтения копия защищена от записи и удаления, пока обрабатывается другой путь.
sealed class RetainedCopy : IDisposable
{
    readonly Chain chain;
    readonly FileStream stream;

    RetainedCopy(Item f,CancellationToken cancel)
    {
        chain=new Chain(Parent(f.Path));
        try
        {
            stream=ForHash(f);
            if(Digest(stream,cancel)!=f.Rule.Digest || !f.Stamp.Same(Inspect(f.Path)))
                throw new IOException("Оставляемая копия изменилась.");
        }
        catch {Dispose();throw;}
    }
    internal static string Digest(Stream data,CancellationToken cancel)
    {
        using(var sha=SHA256.Create())
        {
            var chunk=new byte[1024*1024];
            int n;
            while((n=data.Read(chunk,0,chunk.Length))>0)
            {
                cancel.ThrowIfCancellationRequested();
                sha.TransformBlock(chunk,0,n,null,0);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(),0,0);
            return BitConverter.ToString(sha.Hash).Replace("-","");
        }
    }
    internal static RetainedCopy Open(Item chosen,CancellationToken cancel)
    {
        var set=chosen.Copies;
        if(chosen.Rule.Kind!=Kind.Duplicate) return null;
        if(set!=null) foreach(var other in set)
        {
            if(other.Selected || other.Stamp.Index==chosen.Stamp.Index || other.Rule.Digest!=chosen.Rule.Digest)continue;
            cancel.ThrowIfCancellationRequested();
            try {return new RetainedCopy(other,cancel);}
            catch(Exception e) when(Format.Expected(e)){}
        }
        throw new IOException("Не удалось подтвердить наличие другой неизменённой копии.");
    }
    public void Dispose(){ stream?.Dispose();chain.Dispose(); }
}
