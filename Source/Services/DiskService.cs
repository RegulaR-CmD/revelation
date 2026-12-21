using System;
using System.IO;
#if PACKAGED
namespace Revelation;
#endif

internal sealed class DiskService
{
    internal readonly long Total,Free;
    internal double Fraction=>1-(double)Free/Total;
    internal DiskService(string scope)
    {
        var drive=new DriveInfo(scope.Substring(0,3));
        Total=drive.TotalSize;Free=drive.TotalFreeSpace;
        if(Total<=0)throw new IOException("Нет данных о диске.");
    }
}
