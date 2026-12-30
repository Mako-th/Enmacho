namespace TH09.Launch;

/// <summary>起動する<c>th09_drive</c>のexe。</summary>
/// <remarks>ファイル名は開発者版と配布版で違う。<c>GeneratedFileName</c>は<c>TH09.Launch.csproj</c>の<c>Th09GenerateDriveExeName</c>がビルドのたびに作る。子のビルドと同じ<c>$(Th09DriveAssemblyName)</c>を使うので実際のexeの名前と必ず一致する。</remarks>
internal static partial class DriveExecutable
{
    internal static string FileName => GeneratedFileName;

    internal static string Path => System.IO.Path.Combine(AppContext.BaseDirectory, FileName);
}
