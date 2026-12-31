// Checks the packages before they are published, then uses them the way an application does:
//   dotnet run tests/packaging/Check.cs -- packages 11.0.0
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Xml.Linq;

const string Repository = "https://github.com/chrisfactory/SignalR.Proximity";
const string SignalR = "11.0.1";
var packages = Path.GetFullPath(args[0]);
var version = args[1];
var problems = new List<string>();
void Check(bool isRight, string problem) { if (!isRight) problems.Add(problem); }
void Same(string what, IEnumerable<string> expected, IEnumerable<string> actual)
{
    var (e, a) = (expected.ToHashSet(), actual.ToHashSet());
    Check(e.SetEquals(a), $"{what}: missing [{string.Join(", ", e.Except(a))}], unexpected [{string.Join(", ", a.Except(e))}]");
}

// ---- What the packages contain

string[] Library(string id) => [$"lib/net11.0/{id}.dll", $"lib/net11.0/{id}.pdb", $"lib/net11.0/{id}.xml"];
const string Generator = "SignalR.Proximity.TS.ContractGenerator";
var expected = new Dictionary<string, (string[] Files, string[] Dependencies)>
{
    ["SignalR.Proximity.Core"] = (Library("SignalR.Proximity.Core"), []),
    ["SignalR.Proximity"] = (Library("SignalR.Proximity"), [$"SignalR.Proximity.Core {version}", $"Microsoft.AspNetCore.SignalR.Client {SignalR}",
        $"Microsoft.AspNetCore.SignalR.Common {SignalR}", $"Microsoft.Extensions.Options.ConfigurationExtensions {SignalR}"]),
    ["SignalR.Proximity.Hosting"] = (Library("SignalR.Proximity.Hosting"), [$"SignalR.Proximity {version}"]),
    ["SignalR.Proximity.AspNetCore.Extensions"] = (Library("SignalR.Proximity.AspNetCore.Extensions"), [$"SignalR.Proximity {version}"]),
    [Generator] = ([$"analyzers/dotnet/cs/{Generator}.dll", $"build/{Generator}.props", $"build/{Generator}.targets", $"tasks/netstandard2.0/{Generator}.Tasks.dll"], []),
};
var npmPackage = $"signalr-proximity-client-{version}.tgz";
Same("Packages", [.. expected.Keys.Select(id => $"{id}.{version}.symbols.nupkg"), npmPackage], Directory.GetFiles(packages).Select(p => Path.GetFileName(p)!));
Stop();

foreach (var (id, (files, dependencies)) in expected)
{
    using var package = ZipFile.OpenRead(Path.Combine(packages, $"{id}.{version}.symbols.nupkg"));
    Same($"{id}, files", [.. files, $"{id}.nuspec", "README.md", "proximity-128.png"],
        package.Entries.Select(e => e.FullName).Where(n => n is not ("[Content_Types].xml" or "_rels/.rels") && !n.StartsWith("package/")));

    using var nuspec = package.GetEntry($"{id}.nuspec")!.Open();
    var data = XDocument.Load(nuspec).Root!.Elements().Single();
    XElement? Element(string name) => data.Elements().FirstOrDefault(e => e.Name.LocalName == name);
    void Says(string name, string text) => Check(Element(name)?.Value == text, $"{id}, {name}: '{Element(name)?.Value}' instead of '{text}'");
    Says("id", id);
    Says("version", version);
    Says("license", "MIT");
    Says("icon", "proximity-128.png");
    Says("readme", "README.md");
    Says("projectUrl", Repository);
    Says("releaseNotes", $"See {Repository}/releases/tag/{version}");
    foreach (var name in new[] { "authors", "description", "copyright" })
        Check(!string.IsNullOrWhiteSpace(Element(name)?.Value), $"{id}: no {name}");
    Check(Element("description")?.Value.Length > 60, $"{id}: the description is too short");
    Check(Element("tags")?.Value.Split(' ').Contains("signalr") == true, $"{id}: no tag 'signalr'");
    Check(Element("repository")?.Attribute("url")?.Value.StartsWith(Repository) == true && Element("repository")?.Attribute("commit")?.Value.Length == 40, $"{id}: the repository or its commit is missing");
    Same($"{id}, dependencies", dependencies, data.Descendants().Where(e => e.Name.LocalName == "dependency").Select(e => $"{e.Attribute("id")!.Value} {e.Attribute("version")!.Value}"));

    foreach (var entry in package.Entries.Where(e => e.FullName.EndsWith(".dll")))
        CheckAssembly(entry);
    foreach (var entry in package.Entries.Where(e => e.FullName.EndsWith(".pdb")))
        CheckSymbols(entry);
    foreach (var entry in package.Entries.Where(e => e.FullName.EndsWith(".xml") && e.FullName.StartsWith("lib/")))
    {
        using var documentation = entry.Open();
        Check(XDocument.Load(documentation).Descendants("summary").Any(), $"{entry.Name}: no documentation");
    }
}

using (var stream = new GZipStream(File.OpenRead(Path.Combine(packages, npmPackage)), CompressionMode.Decompress))
using (var tar = new TarReader(stream))
{
    var (files, manifest) = (new List<string>(), default(JsonElement));
    while (tar.GetNextEntry() is { } entry)
    {
        files.Add(entry.Name);
        if (entry.Name == "package/package.json")
            manifest = JsonDocument.Parse(entry.DataStream!).RootElement;
    }
    foreach (var file in new[] { "README.md", "LICENSE", "dist/index.js", "dist/index.d.ts" })
        Check(files.Contains("package/" + file), $"{npmPackage}: no {file}");
    Check(files.All(f => f.StartsWith("package/dist/") || f is "package/README.md" or "package/LICENSE" or "package/package.json"), $"{npmPackage}: files that nobody needs");
    Check(files.Count(f => f.EndsWith(".js")) == files.Count(f => f.EndsWith(".d.ts")), $"{npmPackage}: a file has no types");
    Check(manifest.GetProperty("version").GetString() == version, $"{npmPackage}: wrong version");
    Check(manifest.GetProperty("name").GetString() == "@signalr-proximity/client", $"{npmPackage}: wrong name");
    Check(manifest.GetProperty("license").GetString() == "MIT", $"{npmPackage}: wrong license");
    Check(manifest.GetProperty("repository").GetProperty("url").GetString() == $"git+{Repository}.git", $"{npmPackage}: npm refuses a package that comes from another repository");
}
Stop();
Console.WriteLine($"The {expected.Count + 1} packages contain what they must, built in Release.");

// ---- What an application does with them

var work = Directory.CreateTempSubdirectory("proximity-packages-").FullName;
Process? server = null;
try
{
    CopyDirectory(Path.Combine(Path.GetDirectoryName(ThisFile())!, "app"), work);
    Directory.CreateDirectory(Path.Combine(work, "feed"));
    foreach (var id in expected.Keys)
        File.Copy(Path.Combine(packages, $"{id}.{version}.symbols.nupkg"), Path.Combine(work, "feed", $"{id}.{version}.nupkg"));
    // Its own cache: a package of the same version may already be in the one of this machine.
    File.WriteAllText(Path.Combine(work, "nuget.config"), """
        <configuration>
          <config><add key="globalPackagesFolder" value="cache" /></config>
          <packageSources><clear /><add key="feed" value="feed" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
          <packageSourceMapping>
            <packageSource key="feed"><package pattern="SignalR.Proximity*" /></packageSource>
            <packageSource key="nuget.org"><package pattern="*" /></packageSource>
          </packageSourceMapping>
        </configuration>
        """);
    Directory.CreateDirectory(Path.Combine(work, "page"));
    File.WriteAllText(Path.Combine(work, "page", "package.json"), """{ "private": true, "type": "module" }""");

    var page = Path.Combine(work, "page");
    await Task.WhenAll(
        RunAsync("dotnet", $"build App.slnx -c Release -warnaserror -v q -nologo -nodeReuse:false -p:ProximityVersion={version}", work),
        NpmAsync($"install --ignore-scripts --no-audit --no-fund \"{Path.Combine(packages, npmPackage)}\" @microsoft/signalr@11 typescript@5.9 @types/node@22", page));
    if (!File.Exists(Path.Combine(page, "IChat.ts"))) throw new Exception("The generator did not write the TypeScript contract.");
    await RunAsync("node", "node_modules/typescript/bin/tsc --strict --module nodenext --target es2022 --types node page.ts", page);

    server = Process.Start(new ProcessStartInfo("dotnet", [Path.Combine(work, "Server", "bin", "Release", "net11.0", "Server.dll"), "--urls", "http://127.0.0.1:0"]) { RedirectStandardOutput = true, WorkingDirectory = work })!;
    var url = "";
    using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
        while (!url.StartsWith("http"))
            url = await server.StandardOutput.ReadLineAsync(limit.Token) ?? throw new Exception("The server stopped.");
    _ = server.StandardOutput.ReadToEndAsync();

    // Each one waits for the message of the two others: both must be there.
    await Task.WhenAll(
        RunAsync("dotnet", $"\"{Path.Combine(work, "Client", "bin", "Release", "net11.0", "Client.dll")}\" {url}", work),
        RunAsync("node", $"page.js {url}", page));
    Console.WriteLine("Installed in empty projects: a server, a .NET program and a page exchanged their messages.");
}
finally
{
    if (server is { HasExited: false }) { server.Kill(entireProcessTree: true); server.WaitForExit(); }
    try { Directory.Delete(work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
}

void Stop()
{
    if (problems.Count == 0) return;
    foreach (var problem in problems) Console.Error.WriteLine($"::error::{problem}");
    Environment.Exit(1);
}

void CheckAssembly(ZipArchiveEntry entry)
{
    using var image = new PEReader(Copy(entry));
    var reader = image.GetMetadataReader();
    var attributes = reader.GetAssemblyDefinition().GetCustomAttributes().Select(reader.GetCustomAttribute)
        .Select(a => (Name: NameOf(reader, a), Value: reader.GetBlobReader(a.Value))).ToLookup(a => a.Name, a => a.Value);
    string? Text(string name)
    {
        if (!attributes[name].Any()) return null;
        var blob = attributes[name].First();
        blob.ReadUInt16();
        return blob.ReadSerializedString();
    }
    Check(Text("AssemblyConfigurationAttribute") == "Release", $"{entry.Name}: built in {Text("AssemblyConfigurationAttribute")}");
    Check(Text("AssemblyInformationalVersionAttribute")?.Split('+')[0] == version, $"{entry.Name}: version {Text("AssemblyInformationalVersionAttribute")}");
    foreach (var value in attributes["DebuggableAttribute"])
    {
        var blob = value;
        blob.ReadUInt16();
        Check((blob.ReadInt32() & (int)DebuggableAttribute.DebuggingModes.DisableOptimizations) == 0, $"{entry.Name}: not optimized");
    }
}

static string NameOf(MetadataReader reader, CustomAttribute attribute)
{
    if (attribute.Constructor.Kind != HandleKind.MemberReference) return "";
    var type = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
    return type.Kind == HandleKind.TypeReference ? reader.GetString(reader.GetTypeReference((TypeReferenceHandle)type).Name) : "";
}

void CheckSymbols(ZipArchiveEntry entry)
{
    using var provider = MetadataReaderProvider.FromPortablePdbStream(Copy(entry));
    var reader = provider.GetMetadataReader();
    var outside = reader.Documents.Select(d => reader.GetString(reader.GetDocument(d).Name)).FirstOrDefault(n => !n.StartsWith("/_"));
    Check(outside == null, $"{entry.Name}: names a file of the machine that built it, {outside}");
    var sourceLink = new Guid("CC110556-A091-4D38-9FEC-25AB9A351A6A");
    Check(reader.CustomDebugInformation.Any(h => reader.GetGuid(reader.GetCustomDebugInformation(h).Kind) == sourceLink), $"{entry.Name}: a debugger cannot find the source (SourceLink)");
}

static MemoryStream Copy(ZipArchiveEntry entry)
{
    var copy = new MemoryStream();
    using (var stream = entry.Open()) stream.CopyTo(copy);
    copy.Position = 0;
    return copy;
}

static void CopyDirectory(string from, string to)
{
    foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
    {
        var target = Path.Combine(to, Path.GetRelativePath(from, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target);
    }
}

static Task NpmAsync(string arguments, string directory) =>
    OperatingSystem.IsWindows() ? RunAsync("cmd", $"/c npm {arguments}", directory) : RunAsync("npm", arguments, directory);

static async Task RunAsync(string program, string arguments, string directory)
{
    using var process = Process.Start(new ProcessStartInfo(program, arguments) { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true })!;
    var (output, errors) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
    using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(4));
    try { await process.WaitForExitAsync(limit.Token); }
    catch (OperationCanceledException) { process.Kill(entireProcessTree: true); }
    if (process.ExitCode != 0) throw new Exception($"{program} {arguments}\n{await output}\n{await errors}");
}

static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
