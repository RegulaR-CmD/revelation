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
    void RegisterApplications()
    {
        Cache(local,@"pip\Cache","pip",PackageRisk);
        Cache(local,@"uv\cache","uv","Общее хранилище Python. Закройте uv. Пакеты могут понадобиться для сборки. Файлы с жёсткими ссылками исключены.",false);
        Cache(local,@"npm-cache\_cacache","npm",PackageRisk);
        Cache(roam,@"npm-cache\_cacache","npm",PackageRisk);
        Cache(local,@"NuGet\v3-cache","NuGet · HTTP",PackageRisk);
        Cache(local,@"Yarn\Cache","Yarn",PackageRisk,false);
        Cache(local,@"electron\Cache","Electron",PackageRisk);
        Cache(local,@"Nuitka\Nuitka\Cache\downloads","Nuitka",PackageRisk,false);
        Cache(local,@"pnpm-cache","pnpm",PackageRisk,false);
        Cache(local,@"D3DSCache","DirectX",ShaderRisk);
        Cache(local,@"NVIDIA\DXCache","NVIDIA · DirectX",ShaderRisk);
        Cache(local,@"NVIDIA\GLCache","NVIDIA · OpenGL",ShaderRisk);
        Cache(local,@"AMD\DxCache","AMD · DirectX",ShaderRisk);
        Cache(local,@"AMD\GLCache","AMD · OpenGL",ShaderRisk);
        Cache(local,@"Unity\Caches\bee","Unity · Bee",BuildRisk,false);
        Cache(local,@"CapCut\User Data\Cache","CapCut","В кэше могут быть нужные эффекты и медиа. Проверьте проекты. Закройте CapCut и сохраните проекты.",false);
        Cache(local,@"Battle.net\Cache","Battle.net",BrowserRisk);
        Cache(roam,@"Code\CachedData","VS Code · код",BrowserRisk);
        foreach(string program in new[]{"Code","Discord","Slack","Spotify","Antigravity","UnityHub","Riot Client","Teams"})
            Web(Join(roam,program),program=="Code"?"VS Code":program);
        Web(Join(local,@"Steam\htmlcache\Default"),"Steam");
        RegisterBrowsers();
        Cache(local,@"Microsoft\VisualStudio\ComponentModelCache","Visual Studio · компоненты",BuildRisk,false);
        Cache(roam,@"Code\CachedExtensions","VS Code · расширения",PackageRisk,false);
        Cache(local,@"UnrealEngine\Common\DerivedDataCache","Unreal Engine · DerivedDataCache",BuildRisk,false);
        Cache(local,@"NVIDIA Corporation\NV_Cache","NVIDIA · шейдеры",ShaderRisk);
        Cache(local,@"EpicGamesLauncher\Saved\webcache","Epic Games · webcache",BrowserRisk,false);
    }
    void Cache(string root,string relative,string app,string risk,bool allow=true)
    {
        if(string.IsNullOrEmpty(root)||root.Length<=3) return;
        var p=Join(root,relative);
        caches[p]=new Rule(p,app,risk,"\uE950",allow,Kind.Cache);
    }
    void Web(string root,string name)
    {
        foreach(var part in new[]{"Cache","Code Cache","GPUCache"}) Cache(root,part,name+" · "+part,BrowserRisk);
    }
}
