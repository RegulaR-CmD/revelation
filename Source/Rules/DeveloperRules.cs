using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
#if PACKAGED
using static Revelation.Native;
namespace Revelation;
#else
using static Native;
#endif

internal sealed partial class Rules
{
    internal Rule Build(string p, HashSet<string> peers)
    {
        string d=Leaf(p);
        if(CI.Equals(d,"target") && peers.Contains("Cargo.toml")) return new Rule(p,"Rust · target",BuildRisk,"\uE943",false,Kind.Build);
        if(CI.Equals(d,"Library") && peers.Contains("Assets") && peers.Contains("ProjectSettings") && peers.Contains("Packages"))
            return new Rule(p,"Unity · Library","Папка импорта Unity. Проверьте резервные копии проекта. Повторный импорт может занять много времени.","\uE943",false,Kind.Build);
        if(CI.Equals(d,"obj") && peers.Any(n=>n.EndsWith(".csproj",StringComparison.OrdinalIgnoreCase)||n.EndsWith(".fsproj",StringComparison.OrdinalIgnoreCase)))
            return new Rule(p,".NET · obj",BuildRisk,"\uE943",false,Kind.Build);
        if((CI.Equals(d,".next")||CI.Equals(d,".nuxt")||CI.Equals(d,".parcel-cache")||CI.Equals(d,".svelte-kit")) && peers.Contains("package.json"))
            return new Rule(p,"Веб-сборка · "+d,BuildRisk,"\uE943",false,Kind.Build);
        if(CI.Equals(d,"build") && (peers.Contains("build.gradle")||peers.Contains("build.gradle.kts")||peers.Contains("CMakeLists.txt")))
            return new Rule(p,"Сборка · build",BuildRisk,"\uE943",false,Kind.Build);
        if(CI.Equals(d,"__pycache__")) return new Rule(p,"Python · байт-код",BuildRisk,"\uE943",false,Kind.Build);
        return null;
    }
}
