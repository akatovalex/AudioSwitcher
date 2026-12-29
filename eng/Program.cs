using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

const string version = "1.3.6", branch = "release/" + version, tag = "v" + version;
var root = Directory.GetCurrentDirectory();
try
{
    if (args is ["build"])
    {
        Build(root);
        return 0;
    }
    if (args.Length is < 1 or > 2 || args[0] is not ("prepare" or "publish"))
        throw new ArgumentException("Use build, prepare [repo] or publish [repo].");
    string repo = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args.Length == 2 ? args[1] : @"D:\ai\AudioSwitch"));
    const string localBranch = branch + "-Release";
    string tree = repo + "-" + tag + "-Release";
    var files = JsonSerializer.Deserialize<ReleaseFile[]>(File.ReadAllText(Path.Combine(root,"files.json")));
    if (files is not { Length: >0 } || files.Any(f => f==null || string.IsNullOrEmpty(f.path) ||
        f.accept is not { Length: >0 } || !f.accept.Contains(f.hash)) ||
        files.Select(f=>f.path).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=files.Length)
        throw new InvalidDataException("Invalid files.json. Extract the full package again.");
    string[] required = ["AudioSwitch.csproj","AudioSwitch.manifest","eng/Program.cs","Build.bat",
        "README.md","CHANGELOG.md","RELEASE-"+version+".md","VALIDATION-"+version+".md",
        "checks/Program.cs","checks/Wpf/Smoke.cs",".github/workflows/audioswitch-release.yml"];
    if(required.Except(files.Select(f=>f.path)).FirstOrDefault() is string missing)
        throw new InvalidDataException("Missing manifest entry: "+missing);
    string Source(ReleaseFile file) => Path.Combine(root, "source", file.path);
    string Target(ReleaseFile file) => Path.Combine(tree, file.path);
    foreach (var file in files)
    {
        if (!Regex.IsMatch(file.path, @"^[a-zA-Z0-9_.-]+(/[a-zA-Z0-9_.-]+)*$") ||
            file.path.Split('/').Any(part => part is "." or ".." || part.Equals(".git",StringComparison.OrdinalIgnoreCase)) ||
            !File.Exists(Source(file)))
            throw new InvalidDataException("Invalid or missing package path: " + Source(file));
        var actual = Hash(Source(file));
        if (actual != file.hash)
            throw new InvalidDataException($"Package checksum mismatch: {Source(file)}; expected={file.hash}; actual={actual}");
    }
    string Git(string dir, params string[] cmd) => Run(dir,"git",["--no-pager",..cmd],true);
    string remote = Git(repo, "remote","get-url","--push","origin");
    Console.WriteLine($"Local branch {localBranch} / remote branch {branch} / tag {tag} / worktree {tree}");
    Git(repo,"fetch","origin","refs/heads/main:refs/remotes/origin/main");
    var basis = Git(repo,"rev-parse","origin/main");
    if (Git(repo,"ls-remote","--refs","origin","refs/tags/"+tag,"refs/heads/"+branch) != "")
        throw new InvalidOperationException("Remote tag or branch already exists. Check GitHub Releases and Actions.");
    bool prepare = args[0] == "prepare";
    if (!prepare && !Directory.Exists(tree))
        throw new InvalidOperationException($"No worktree for {tag}. Run Prepare.bat and wait for 'Ready locally' before publishing.");
    if (prepare && !Directory.Exists(tree))
        Git(repo,"worktree","add","--no-track","-b",localBranch,tree,"origin/main");
    if (!File.Exists(Path.Combine(tree,".git")) || Git(tree,"branch","--show-current")!=localBranch ||
        Git(tree,"remote","get-url","--push","origin")!=remote ||
        Git(repo,"rev-parse","--path-format=absolute","--git-common-dir")!=Git(tree,"rev-parse","--path-format=absolute","--git-common-dir"))
        throw new InvalidOperationException("Expected the separate worktree for "+localBranch);
    var expected = files.Select(f=>f.path).ToHashSet(StringComparer.Ordinal);
    string[] images = ["mixer.png", "mini.png", "tray.png"];
    foreach (var image in images) expected.Add("docs/screenshots/" + image);
    var head = Git(tree,"rev-parse","HEAD");
    void CheckPaths()
    {
        foreach (var name in Git(tree,"diff","--name-only","-z",basis,"--").Split('\0',StringSplitOptions.RemoveEmptyEntries))
            if (!expected.Contains(name)) throw new InvalidOperationException("Unexpected release change: "+name);
    }
    void Verify()
    {
        foreach (var f in files)
            if (Hash(Target(f)) != f.hash) throw new InvalidDataException("Changed file: "+f.path);
        CheckPaths();
    }
    if (prepare && head == basis)
    {
        CheckPaths();
        if (Git(tree,"diff","--name-only")!="") throw new InvalidOperationException("Review unstaged changes in "+tree);
        foreach (var f in files)
        {
            string path = Target(f);
            for (string? p=path; p!=null && p!=tree; p=Path.GetDirectoryName(p))
                if ((File.Exists(p) || Directory.Exists(p)) && File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Linked path: "+p);
            // A committed README may be customized independently of the app version.
            if (f.path == "README.md" && Git(tree,"ls-files","--",f.path) == f.path &&
                Git(tree,"diff","--cached","--name-only","--",f.path) == "") continue;
            if (File.Exists(path) && !f.accept.Contains(Hash(path)))
                throw new InvalidDataException("Unexpected source version. Review "+path);
        }
        foreach (var file in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Target(file))!);
            File.Copy(Source(file),Target(file),true);
        }
        Git(tree,["add","--",..files.Select(f=>f.path)]);
        Verify();
        Git(tree,"diff","--cached","--check");
        Console.WriteLine(Git(tree,"diff","--cached","--stat"));
        try { Build(tree); }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Build failed for {tag}. No release commit was created. Fix the error above and rerun Prepare.bat. Do not run Publish.bat yet. {ex.Message}",ex);
        }
        var docs = Path.Combine(tree,"docs","screenshots");
        Directory.CreateDirectory(docs);
        foreach (var image in images)
        {
            var input = OperatingSystem.IsWindows()
                ? Path.Combine(tree, "artifacts", "screenshots", image)
                : Path.Combine(root, "source", "docs", "screenshots", image);
            var png = File.ReadAllBytes(input);
            if (png.Length < 1024 || !png.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}))
                throw new InvalidDataException("Invalid screenshot: " + image);
            var output = Path.Combine(docs,image);
            if (File.Exists(output) && Git(tree,"ls-files","--","docs/screenshots/"+image) == "")
                throw new IOException("Untracked file: "+image);
            File.Copy(input,output,true);
            Git(tree,"add","--","docs/screenshots/"+image);
        }
        Verify();
        if (Git(tree,"diff","--name-only")!="") throw new InvalidOperationException("Files changed during build.");
        Console.WriteLine(Git(tree,"commit","-F",Path.Combine(root,"commit.txt")));
        head=Git(tree,"rev-parse","HEAD");
    }
    if (head==basis)
        throw new InvalidOperationException($"No release commit for {tag}. Preparation did not finish. Run Prepare.bat and wait for 'Ready locally'. Nothing pushed.");
    var parent=Git(tree,"show","-s","--format=%P",head);
    if (parent!=basis)
        throw new InvalidOperationException($"Release parent {parent} differs from origin/main {basis}. Review history in {tree}. Nothing pushed.");
    var status=Git(tree,"status","--porcelain");
    if (status!="")
        throw new InvalidOperationException($"Uncommitted changes in {tree}. Review these paths before publishing. Nothing pushed.\n{status}");
    Verify();
    foreach (var image in images)
        if (Git(tree,"ls-files","--","docs/screenshots/"+image) == "")
            throw new InvalidDataException("Missing screenshot: "+image);
    Git(tree,"diff","--check",basis,head);
    Console.WriteLine(Git(tree,"log","-1","--oneline"));
    if (prepare)
    {
        Console.WriteLine("Ready locally. Nothing pushed. Check artifacts/"+tag+"/AudioSwitch.exe before Publish.bat.");
        return 0;
    }
    Run(tree,"git",["--no-pager","push","--atomic","origin",head+":refs/heads/main",
        head+":refs/heads/"+branch,head+":refs/tags/"+tag]);
    Console.WriteLine("Pushed "+tag+". Check GitHub Actions > AudioSwitch Windows release.");
    return 0;
}
catch(Exception ex)
{
    Console.Error.WriteLine("STOP: "+ex.Message);
    return 1;
}

static string Run(string cwd, string program, string[] args, bool capture=false)
{
    var start = new ProcessStartInfo(program){WorkingDirectory=cwd,UseShellExecute=false,RedirectStandardOutput=capture};
    start.Environment["GIT_PAGER"]="cat";
    foreach(var arg in args) start.ArgumentList.Add(arg);
    using var p = Process.Start(start) ?? throw new Exception("Could not start "+program);
    string result = capture ? p.StandardOutput.ReadToEnd().TrimEnd('\r','\n') : "";
    p.WaitForExit();
    if (p.ExitCode != 0)
    {
        if (result.Length>0) Console.Error.WriteLine(result);
        throw new Exception($"{program} {string.Join(" ",args.Take(2))} failed ({p.ExitCode}). See output above.");
    }
    return result;
}

static void Build(string dir)
{
    const string project = "AudioSwitch.csproj";
    var xml = XDocument.Load(Path.Combine(dir,project));
    if (xml.Descendants("Version").Single().Value != version) throw new Exception("Project version mismatch.");
    void Dotnet(params string[] cmd) => Run(dir,"dotnet",cmd);
    Dotnet("run","--project","checks/AudioSwitch.Checks.csproj","-c","Release");
    Dotnet("build",project,"-c","Release","-p:EnableWindowsTargeting=true");
    if (OperatingSystem.IsWindows())
        Dotnet("run","--project","checks/Wpf/WpfSmoke.csproj","-c","Release","--","--screenshots",Path.Combine(dir,"artifacts","screenshots"));
    else
    {
        Dotnet("build","checks/Wpf/WpfSmoke.csproj","-c","Release","-p:EnableWindowsTargeting=true");
        Console.WriteLine("Non-Windows cross-build: WPF checks compiled only.");
    }
    Dotnet("list",project,"package","--vulnerable","--include-transitive");
    var folder = Path.Combine(dir,"artifacts",tag);
    Directory.CreateDirectory(folder);
    // Never accept a stale executable or checksum from an earlier build.
    foreach (var name in new[] { "AudioSwitch.exe", "SHA256SUMS.txt" })
        File.Delete(Path.Combine(folder,name));
    Dotnet("publish",project,"-c","Release","-r","win-x64","--self-contained","true",
        "-p:EnableWindowsTargeting=true","-p:PublishSingleFile=true","-p:PublishTrimmed=false",
        "-p:EnableCompressionInSingleFile=true","-p:DebugType=None","-o",folder);
    string exe = Path.Combine(folder,"AudioSwitch.exe");
    if (OperatingSystem.IsWindows() && FileVersionInfo.GetVersionInfo(exe).FileVersion!=Version.Parse(version + (version.Split('.').Length == 3 ? ".0" : "")).ToString(4))
        throw new Exception("EXE version mismatch");
    using var stream = File.OpenRead(exe);
    var sum=Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant()+"  AudioSwitch.exe";
    File.WriteAllText(Path.Combine(folder,"SHA256SUMS.txt"),sum+"\n",Encoding.ASCII);
    Console.WriteLine(exe+"\n"+sum);
}

static string Hash(string path)
{
    if (path.EndsWith(".ico")) return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    var body=File.ReadAllText(path).Replace("\r\n","\n").TrimEnd();
    if (Path.GetFileName(path)=="AudioSwitch.csproj")
        body=Regex.Replace(Regex.Replace(body,@"1\.2\.1\b","1.2.0"),@">\s+<","><");
    return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
}

record ReleaseFile(string path, string hash, string[] accept);
