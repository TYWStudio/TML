Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>基岩版实例的一个原生模组 / LIP 软件包条目。</summary>
Public Class BedrockModInfo
    Public Property Name As String = ""
    Public Property Version As String = ""
    Public Property Type As String = ""
    Public Property Author As String = ""
    Public Property Description As String = ""
    Public Property Entry As String = ""
    ''' <summary>模组目录或散落文件的完整路径。</summary>
    Public Property Path As String = ""
    Public Property Enabled As Boolean = True
    ''' <summary>manifest / lip / dll / file / folder。</summary>
    Public Property Source As String = "manifest"
End Class

''' <summary>
''' 基岩版内置模组管理：参照 LeviLauncher 的目录约定，模组归属于单个版本实例的 mods\ 文件夹，
''' 支持 LeviLamina 加载器、LIP 包、.mcmod 包、.zip 包以及单个 .dll 原生模组。
''' 启用/禁用通过 manifest.json ↔ manifest.json.close 切换，不删除文件。
''' </summary>
Public Module ModBedrockMod

    Public Const LeviLaminaApi As String = "https://api.github.com/repos/LiteLDev/LeviLamina/releases/latest"

    ''' <summary>当前基岩版实例自己的 mods 目录。</summary>
    Public Function BedrockModFolder(Instance As McInstance) As String
        Return PathUtils.AddSlashSuffix(Instance.PathVersion) & "mods\"
    End Function

    Private Function LipFolder(Instance As McInstance) As String
        Return PathUtils.AddSlashSuffix(Instance.PathVersion) & ".lip\"
    End Function

    Private Function LipStatePath(Instance As McInstance) As String
        Return LipFolder(Instance) & "state.json"
    End Function

    ''' <summary>读取 .lip\state.json（已安装的 LIP 软件包记录）。</summary>
    Public Function BedrockLipState(Instance As McInstance) As JObject
        Try
            Dim Path = LipStatePath(Instance)
            If FileUtils.Exists(Path) Then Return JObject.Parse(FileUtils.ReadAsString(Path))
        Catch ex As Exception
            Logger.Warn(ex, "读取 .lip\state.json 失败")
        End Try
        Return New JObject()
    End Function

    Private Sub BedrockLipStateSave(Instance As McInstance, State As JObject)
        If State Is Nothing Then Return
        DirectoryUtils.Create(LipFolder(Instance))
        FileUtils.Write(LipStatePath(Instance), State.ToString(Newtonsoft.Json.Formatting.Indented))
    End Sub

    Private Sub BedrockLipRecord(Instance As McInstance, Name As String, Version As String, FileName As String)
        If String.IsNullOrWhiteSpace(Name) Then Return
        Dim State = BedrockLipState(Instance)
        Dim Packages = TryCast(State("packages"), JArray)
        If Packages Is Nothing Then
            Packages = New JArray()
            State("packages") = Packages
        End If
        Dim Found As JObject = Nothing
        For Each Token In Packages
            Dim Obj = TryCast(Token, JObject)
            If Obj IsNot Nothing AndAlso If(Obj("name")?.ToString(), "") = Name Then
                Found = Obj
                Exit For
            End If
        Next
        If Found Is Nothing Then
            Found = New JObject()
            Packages.Add(Found)
        End If
        Found("name") = Name
        Found("version") = Version
        Found("source") = FileName
        Found("enabled") = True
        BedrockLipStateSave(Instance, State)
    End Sub

    ''' <summary>读出模组目录里的 manifest.json（兼容已禁用的 manifest.json.close）。</summary>
    Private Function ReadModManifest(Folder As String, ByRef Enabled As Boolean) As JObject
        Dim ActivePath As String = PathUtils.AddSlashSuffix(Folder) & "manifest.json"
        Dim ClosedPath As String = PathUtils.AddSlashSuffix(Folder) & "manifest.json.close"
        If FileUtils.Exists(ActivePath) Then
            Enabled = True
            Try
                Return JObject.Parse(IO.File.ReadAllText(ActivePath, Encoding.UTF8))
            Catch ex As Exception
                Logger.Warn(ex, "解析模组清单失败：" & ActivePath)
                Return Nothing
            End Try
        End If
        If FileUtils.Exists(ClosedPath) Then
            Enabled = False
            Try
                Return JObject.Parse(IO.File.ReadAllText(ClosedPath, Encoding.UTF8))
            Catch ex As Exception
                Logger.Warn(ex, "解析已禁用模组清单失败：" & ClosedPath)
                Return Nothing
            End Try
        End If
        Return Nothing
    End Function

    ''' <summary>列出实例 mods\ 下的已安装模组及尚未导入的散落文件。</summary>
    Public Function BedrockModList(Instance As McInstance) As List(Of BedrockModInfo)
        Dim Result As New List(Of BedrockModInfo)
        If Instance Is Nothing OrElse Not Instance.IsBedrock Then Return Result
        Dim Folder As String = BedrockModFolder(Instance)
        If DirectoryUtils.Exists(Folder) Then
            For Each SubDir In Directory.GetDirectories(Folder)
                If Path.GetFileName(SubDir).StartsWith("_import_tmp") Then Continue For
                Try
                    Dim Enabled As Boolean = True
                    Dim Json = ReadModManifest(SubDir, Enabled)
                    Dim Info As New BedrockModInfo With {
                        .Path = SubDir,
                        .Enabled = Enabled,
                        .Name = Path.GetFileName(SubDir.TrimEnd("\"c))}
                    If Json IsNot Nothing Then
                        Info.Name = If(Json("name")?.ToString(), Info.Name)
                        Info.Version = If(Json("version")?.ToString(), "")
                        Info.Type = If(Json("type")?.ToString(), "")
                        Info.Author = If(Json("author")?.ToString(), "")
                        Info.Description = If(Json("description")?.ToString(), "")
                        Info.Entry = If(Json("entry")?.ToString(), "")
                        Info.Source = "manifest"
                    Else
                        Dim Dlls = Directory.GetFiles(SubDir, "*.dll")
                        Info.Type = If(Dlls.Length > 0, "未托管 DLL", "文件夹")
                        Info.Entry = If(Dlls.Length > 0, Path.GetFileName(Dlls(0)), "")
                        Info.Source = "folder"
                    End If
                    Result.Add(Info)
                Catch ex As Exception
                    Logger.Warn(ex, "读取基岩版模组失败：" & SubDir)
                End Try
            Next
            For Each FilePath In Directory.GetFiles(Folder)
                Dim Ext As String = IO.Path.GetExtension(FilePath).ToLowerInvariant()
                If Ext <> ".dll" AndAlso Ext <> ".zip" AndAlso Ext <> ".mcmod" AndAlso Ext <> ".lip" AndAlso Ext <> ".toml" Then Continue For
                Result.Add(New BedrockModInfo With {
                    .Name = Path.GetFileName(FilePath),
                    .Path = FilePath,
                    .Version = "未导入",
                    .Type = Ext.TrimStart("."c).ToUpperInvariant(),
                    .Enabled = False,
                    .Source = "file"})
            Next
        End If
        Return Result.OrderBy(Function(m) If(m.Source = "file", 1, 0)).ThenBy(Function(m) m.Name).ToList()
    End Function

    ''' <summary>查询 LeviLamina 加载器是否已安装及其版本。</summary>
    Public Function BedrockLeviLaminaVersion(Instance As McInstance) As String
        If Instance Is Nothing Then Return ""
        Try
            Dim Enabled As Boolean = False
            Dim Json = ReadModManifest(PathUtils.AddSlashSuffix(BedrockModFolder(Instance)) & "LeviLamina", Enabled)
            If Json IsNot Nothing Then
                Dim Ver = If(Json("version")?.ToString(), "")
                If Ver <> "" Then Return Ver
            End If
            Dim State = BedrockLipState(Instance)
            Dim Packages = TryCast(State("packages"), JArray)
            If Packages IsNot Nothing Then
                For Each Token In Packages
                    Dim Obj = TryCast(Token, JObject)
                    If Obj IsNot Nothing AndAlso If(Obj("name")?.ToString(), "").Equals("LeviLamina", StringComparison.OrdinalIgnoreCase) Then
                        Return If(Obj("version")?.ToString(), "已安装")
                    End If
                Next
            End If
        Catch ex As Exception
            Logger.Warn(ex, "查询 LeviLamina 状态失败")
        End Try
        Return ""
    End Function

    ''' <summary>安全解压 zip 到目标目录，拒绝 ZIP Slip 路径穿越。</summary>
    Private Sub SafeZipExtract(ZipPath As String, Target As String)
        Directory.CreateDirectory(Target)
        Dim Root As String = PathUtils.AddSlashSuffix(Target)
        Using Archive = IO.Compression.ZipFile.OpenRead(ZipPath)
            For Each Entry In Archive.Entries
                If String.IsNullOrEmpty(Entry.FullName) Then Continue For
                Dim Dest As String = Path.GetFullPath(IO.Path.Combine(Root, Entry.FullName.Replace("/"c, "\"c)))
                If Not Dest.StartsWithF(Root, True) Then Throw New Exception("压缩包包含不安全的路径：" & Entry.FullName)
                If Entry.FullName.EndsWith("/"c) OrElse Entry.FullName.EndsWith("\"c) Then
                    Directory.CreateDirectory(Dest)
                Else
                    Directory.CreateDirectory(IO.Path.GetDirectoryName(Dest))
                    Using Source = Entry.Open()
                        Using Out = IO.File.Create(Dest)
                            Source.CopyTo(Out)
                        End Using
                    End Using
                End If
            Next
        End Using
    End Sub

    Private Function FindModRoot(Folder As String) As String
        If FileUtils.Exists(PathUtils.AddSlashSuffix(Folder) & "manifest.json") OrElse
           FileUtils.Exists(PathUtils.AddSlashSuffix(Folder) & "lip.toml") Then Return Folder
        For Each SubDir In Directory.GetDirectories(Folder)
            Dim Found = FindModRoot(SubDir)
            If Found <> "" Then Return Found
        Next
        Return ""
    End Function

    Private Sub CopyDirectory(Source As String, Dest As String)
        Directory.CreateDirectory(Dest)
        For Each FilePath In Directory.GetFiles(Source)
            IO.File.Copy(FilePath, IO.Path.Combine(Dest, Path.GetFileName(FilePath)), True)
        Next
        For Each SubDir In Directory.GetDirectories(Source)
            CopyDirectory(SubDir, IO.Path.Combine(Dest, Path.GetFileName(SubDir.TrimEnd("\"c))))
        Next
    End Sub

    Private Function CleanFileName(Name As String) As String
        Dim Result As String = ""
        For Each Ch In If(Name, "").ToCharArray()
            If "<>:""/\|?*".IndexOf(Ch) < 0 Then Result &= Ch
        Next
        Return Result.Trim(" "c, "."c)
    End Function

    ''' <summary>
    ''' 导入模组：支持 .mcmod / .zip / .lip 压缩包、.toml（LIP 包）、.dll 原生模组以及模组文件夹。
    ''' 返回 (成功数, 失败数, 说明)。必须在工作线程调用。
    ''' </summary>
    Public Function BedrockModImport(Instance As McInstance, Files As IEnumerable(Of String)) As (Imported As Integer, Failed As Integer, Message As String)
        Dim Imported As Integer = 0, Failed As Integer = 0
        Dim Errors As New List(Of String)
        If Instance Is Nothing OrElse Not Instance.IsBedrock Then Return (0, 0, "请先选择一个基岩版版本")
        Dim Mods As String = BedrockModFolder(Instance)
        Directory.CreateDirectory(Mods)
        Dim Temp As String = PathUtils.AddSlashSuffix(Mods).TrimEnd("\"c) & "_import_tmp"
        For Each Source In Files
            Try
                If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
                Directory.CreateDirectory(Temp)
                Dim Ext As String = IO.Path.GetExtension(Source).ToLowerInvariant()
                Dim Name As String = Path.GetFileNameWithoutExtension(Source)
                If Directory.Exists(Source) Then
                    Name = Path.GetFileName(Source.TrimEnd("\"c))
                    Dim Target = PathUtils.AddSlashSuffix(Mods) & CleanFileName(Name)
                    CopyDirectory(Source, Target)
                    BedrockLipRecord(Instance, CleanFileName(Name), "", Path.GetFileName(Source))
                ElseIf Ext = ".dll" Then
                    '单个 dll 生成 LeviLauncher 兼容的 manifest.json 后放入独立模组目录
                    Dim Target = PathUtils.AddSlashSuffix(Mods) & CleanFileName(Name)
                    Directory.CreateDirectory(Target)
                    IO.File.Copy(Source, IO.Path.Combine(Target, Path.GetFileName(Source)), True)
                    Dim Manifest As New JObject From {
                        {"name", CleanFileName(Name)},
                        {"version", "0.0.0"},
                        {"type", "preload-native"},
                        {"entry", Path.GetFileName(Source)},
                        {"author", ""}}
                    IO.File.WriteAllText(IO.Path.Combine(Target, "manifest.json"), Manifest.ToString(Newtonsoft.Json.Formatting.Indented), Encoding.UTF8)
                ElseIf Ext = ".toml" Then
                    'LIP 包定义文件
                    Dim Target = PathUtils.AddSlashSuffix(Mods) & CleanFileName(Name)
                    Directory.CreateDirectory(Target)
                    IO.File.Copy(Source, IO.Path.Combine(Target, "lip.toml"), True)
                    BedrockLipRecord(Instance, CleanFileName(Name), "", Path.GetFileName(Source))
                ElseIf Ext = ".zip" OrElse Ext = ".mcmod" OrElse Ext = ".lip" Then
                    SafeZipExtract(Source, Temp)
                    Dim Root As String = FindModRoot(Temp)
                    If Root = "" Then Throw New Exception("压缩包里没有找到 manifest.json 或 lip.toml")
                    Dim ManifestPath As String = PathUtils.AddSlashSuffix(Root) & "manifest.json"
                    Dim LipPath As String = PathUtils.AddSlashSuffix(Root) & "lip.toml"
                    If FileUtils.Exists(ManifestPath) Then
                        Try
                            Dim Obj = JObject.Parse(IO.File.ReadAllText(ManifestPath, Encoding.UTF8))
                            Name = If(Obj("name")?.ToString(), Name)
                        Catch
                        End Try
                    End If
                    Dim Target As String = PathUtils.AddSlashSuffix(Mods) & CleanFileName(Name)
                    Dim Index As Integer = 2
                    While DirectoryUtils.Exists(Target)
                        Target = PathUtils.AddSlashSuffix(Mods) & CleanFileName(Name) & "_" & Index
                        Index += 1
                    End While
                    CopyDirectory(Root, Target)
                    BedrockLipRecord(Instance, CleanFileName(Name), "", Path.GetFileName(Source))
                    If FileUtils.Exists(LipPath) Then Logger.Info($"[BedrockMod] 已导入 LIP 包：{Name}")
                Else
                    Throw New Exception("不支持的文件格式：" & Ext)
                End If
                Imported += 1
                Logger.Info($"[BedrockMod] 已导入模组：{Name}（{Source}）")
            Catch ex As Exception
                Failed += 1
                Errors.Add(Path.GetFileName(Source) & "：" & ex.Message)
                Logger.Error(ex, "导入基岩版模组失败：" & Source)
            Finally
                Try
                    If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
                Catch
                End Try
            End Try
        Next
        Dim Msg As String = If(Errors.Any, String.Join(vbCrLf, Errors.Take(3)), "")
        Return (Imported, Failed, Msg)
    End Function

    ''' <summary>启用或禁用一个模组（manifest.json ↔ manifest.json.close）。</summary>
    Public Sub BedrockModToggle(Instance As McInstance, Info As BedrockModInfo)
        If Instance Is Nothing OrElse Info Is Nothing Then Return
        If Info.Source = "file" Then Throw New Exception("请先导入该模组文件后再切换启用状态")
        Dim Folder As String = If(Directory.Exists(Info.Path), Info.Path, "")
        If Folder = "" Then Throw New Exception("找不到模组目录：" & Info.Path)
        Dim Active As String = PathUtils.AddSlashSuffix(Folder) & "manifest.json"
        Dim Closed As String = PathUtils.AddSlashSuffix(Folder) & "manifest.json.close"
        If FileUtils.Exists(Active) Then
            IO.File.Move(Active, Closed)
        ElseIf FileUtils.Exists(Closed) Then
            IO.File.Move(Closed, Active)
        Else
            '没有清单的目录补一份，便于统一启用/禁用
            Dim Manifest As New JObject From {
                {"name", Info.Name},
                {"version", If(Info.Version, "0.0.0")},
                {"type", If(Info.Type, "preload-native")},
                {"entry", Info.Entry},
                {"author", ""}}
            IO.File.WriteAllText(Active, Manifest.ToString(Newtonsoft.Json.Formatting.Indented), Encoding.UTF8)
        End If
    End Sub

    ''' <summary>删除一个已安装的模组，同时清理 LIP 元数据。</summary>
    Public Sub BedrockModDelete(Instance As McInstance, Info As BedrockModInfo)
        If Instance Is Nothing OrElse Info Is Nothing Then Return
        If DirectoryUtils.Exists(Info.Path) Then
            Directory.Delete(Info.Path, True)
        ElseIf FileUtils.Exists(Info.Path) Then
            IO.File.Delete(Info.Path)
        End If
        Dim State = BedrockLipState(Instance)
        Dim Packages = TryCast(State("packages"), JArray)
        If Packages IsNot Nothing Then
            For i As Integer = Packages.Count - 1 To 0 Step -1
                Dim Obj = TryCast(Packages(i), JObject)
                If Obj IsNot Nothing AndAlso If(Obj("name")?.ToString(), "") = Info.Name Then Packages.RemoveAt(i)
            Next
            BedrockLipStateSave(Instance, State)
        End If
    End Sub

    ''' <summary>
    ''' 安装 LeviLamina 加载器。优先使用传入的本地 zip/dll；否则从 LeviLamina 官方 Release 下载。
    ''' 必须在工作线程调用。返回安装到的目录。
    ''' </summary>
    Public Function BedrockLeviLaminaInstall(Instance As McInstance, Optional LocalFile As String = "") As String
        If Instance Is Nothing OrElse Not Instance.IsBedrock Then Throw New Exception("请先选择一个基岩版版本")
        Dim Target As String = PathUtils.AddSlashSuffix(BedrockModFolder(Instance)) & "LeviLamina"
        Directory.CreateDirectory(Target)
        Dim Version As String = ""
        Dim PackagePath As String = LocalFile
        If String.IsNullOrWhiteSpace(PackagePath) Then
            Hint("正在获取 LeviLamina 最新版本信息……", HintType.Blue)
            Dim JsonText As String = NetRequestByClientRetry(LeviLaminaApi, RequireJson:=True,
                Headers:={{"User-Agent", "TYW Launcher"}})
            Dim Release As JObject = JObject.Parse(JsonText)
            Version = If(Release("tag_name")?.ToString(), "")
            Dim Assets As JArray = TryCast(Release("assets"), JArray)
            Dim Picked As String = ""
            If Assets IsNot Nothing Then
                For Each Token In Assets
                    Dim Obj = TryCast(Token, JObject)
                    If Obj Is Nothing Then Continue For
                    Dim AssetName As String = If(Obj("name")?.ToString(), "")
                    If (AssetName.ToLowerInvariant().Contains("win-x64") OrElse AssetName.ToLowerInvariant().Contains("windows-x64")) AndAlso
                       (AssetName.EndsWithF(".zip", True) OrElse AssetName.EndsWithF(".dll", True)) Then
                        Picked = If(Obj("browser_download_url")?.ToString(), "")
                        If Picked <> "" Then Exit For
                    End If
                Next
            End If
            If Picked = "" Then
                For Each Token In Assets
                    Dim Obj = TryCast(Token, JObject)
                    If Obj Is Nothing Then Continue For
                    Dim AssetName As String = If(Obj("name")?.ToString(), "")
                    If AssetName.EndsWithF(".zip", True) Then
                        Picked = If(Obj("browser_download_url")?.ToString(), "")
                        If Picked <> "" Then Exit For
                    End If
                Next
            End If
            If Picked = "" Then Throw New Exception("LeviLamina 最新发行版里没有找到 Windows x64 安装包，可手动下载后点「导入模组」")
            Dim CacheDir As String = Paths.AppDataThenName & "Cache\"
            DirectoryUtils.Create(CacheDir)
            PackagePath = CacheDir & "LeviLamina-" & CleanFileName(If(Version, "latest")) & IO.Path.GetExtension(Picked)
            Hint("正在下载 LeviLamina " & Version & "……", HintType.Blue)
            NetDownloadByLoader({Picked}, PackagePath)
        End If
        Dim Ext As String = IO.Path.GetExtension(PackagePath).ToLowerInvariant()
        Dim Temp As String = Target & "_tmp"
        Try
            If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
            Directory.CreateDirectory(Temp)
            If Ext = ".dll" Then
                IO.File.Copy(PackagePath, IO.Path.Combine(Temp, "LeviLamina.dll"), True)
            Else
                SafeZipExtract(PackagePath, Temp)
            End If
            Dim Root As String = FindModRoot(Temp)
            If Root = "" Then Root = Temp
            '清掉旧文件后放入新版本，避免残留旧 dll
            For Each FilePath In Directory.GetFiles(Target)
                IO.File.Delete(FilePath)
            Next
            For Each FilePath In Directory.GetFiles(Root)
                IO.File.Copy(FilePath, IO.Path.Combine(Target, Path.GetFileName(FilePath)), True)
            Next
            For Each SubDir In Directory.GetDirectories(Root)
                CopyDirectory(SubDir, IO.Path.Combine(Target, Path.GetFileName(SubDir.TrimEnd("\"c))))
            Next
            Dim DllName As String = "LeviLamina.dll"
            If Not FileUtils.Exists(IO.Path.Combine(Target, DllName)) Then
                Dim Dlls = Directory.GetFiles(Target, "*.dll")
                If Dlls.Length > 0 Then DllName = Path.GetFileName(Dlls(0))
            End If
            Dim Manifest As New JObject From {
                {"name", "LeviLamina"},
                {"version", If(Version, "local")},
                {"type", "levilamina"},
                {"entry", DllName},
                {"author", "LiteLDev"}}
            IO.File.WriteAllText(IO.Path.Combine(Target, "manifest.json"), Manifest.ToString(Newtonsoft.Json.Formatting.Indented), Encoding.UTF8)
            BedrockLipRecord(Instance, "LeviLamina", If(Version, "local"), Path.GetFileName(PackagePath))
            Logger.Info($"[BedrockMod] 已安装 LeviLamina：{Target}")
            Return Target
        Finally
            Try
                If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
            Catch
            End Try
        End Try
    End Function

End Module
