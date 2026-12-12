Imports System.IO
Imports System.Text.Json

''' <summary>
''' Java 自动下载（Linux / macOS 共用）。对应 Windows 版 ModJava.SelectOrDownloadJava：
''' 电脑里没有满足版本要求的 Java 时，从 Mojang / BMCLAPI 的 java-runtime all.json
''' 挑一个与平台、架构、所需大版本匹配的运行时，下载 manifest 列出的文件到本地，
''' 再刷新 ModJava 的列表。下载到 RuntimeDir\&lt;组件名&gt;\，与系统 Java 完全隔离。
''' </summary>
Public Module ModJavaDownload

    Private Const AllJsonOfficial As String =
        "https://piston-meta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json"
    Private Const AllJsonMirror As String =
        "https://bmclapi2.bangbang93.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json"

    ''' <summary>Mojang 的组件名 → Java 主版本。alpha=16 / beta,gamma=17 / delta=21 / epsilon=25 / legacy=8。</summary>
    Private ReadOnly ComponentMajor As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase) From {
        {"jre-legacy", 8},
        {"java-runtime-alpha", 16},
        {"java-runtime-beta", 17},
        {"java-runtime-gamma", 17},
        {"java-runtime-gamma-snapshot", 17},
        {"java-runtime-delta", 21},
        {"java-runtime-epsilon", 25}
    }

    ''' <summary>当前平台在 all.json 里的键。</summary>
    Private ReadOnly Property PlatformKey As String
        Get
            If ModPlatform.IsMac Then Return If(ModPlatform.IsArm64, "mac-os-arm64", "mac-os")
            ' Mojang 官方 only 提供 x64 的 linux 运行时；arm64 Linux 走系统 Java，
            ' 这里保留 "linux" 仅在 x64 上调用（EnsureJava 会先拦截 arm64）。
            Return "linux"
        End Get
    End Property

    ''' <summary>
    ''' 确保存在满足 required 的 Java。先刷新本地列表并用 ModJava.Best 挑；
    ''' 挑不到就自动下载一个，再返回探测到的 Java。失败抛异常（带可操作的说明）。
    ''' </summary>
    ''' <param name="required">版本 JSON 要求的 Java 主版本（0 = 任意）。</param>
    ''' <param name="report">下载进度回调：0~1，说明文字。</param>
    ''' <param name="cancel">返回 True 表示用户取消。</param>
    Public Function EnsureJava(required As Integer,
                               Optional report As Action(Of Double, String) = Nothing,
                               Optional cancel As Func(Of Boolean) = Nothing) As JavaItem
        If cancel Is Nothing Then cancel = Function() False

        ' 用户在「设置 → 启动 → Java 路径」里手动指定的优先（文件存在且能被探测到就直接用）
        Dim manual = ModSettings.GetString("LaunchJavaExe", "")
        If Not String.IsNullOrWhiteSpace(manual) AndAlso File.Exists(manual) Then
            ModJava.Invalidate()
            Dim hit = ModJava.ListJava().FirstOrDefault(Function(j) String.Equals(j.Path, manual, StringComparison.OrdinalIgnoreCase))
            If hit IsNot Nothing AndAlso hit.Major > 0 Then Return hit
            ' 探测不到版本也别硬用：落到下面的自动检测/下载，避免把一个来路不明的 exe 当 Java 启动
        End If

        ModJava.Invalidate()
        Dim local = ModJava.Best(required)
        If local IsNot Nothing Then Return local

        ' arm64 Linux 上 Mojang 没有官方原生运行时，不能拿 x64 的凑数：
        ' 下载下来要么跑不起来，要么走 qemu 极慢。明确提示装系统 OpenJDK。
        If ModPlatform.IsLinux AndAlso ModPlatform.IsArm64 Then
            Throw New Exception("未找到可用的 Java " & If(required > 0, required.ToString(), "") &
                                "。ARM64 Linux 没有可自动下载的官方运行时，请安装系统 OpenJDK " &
                                If(required > 0, "（Java " & required & " 或更高）", "") &
                                "：sudo apt install openjdk-17-jdk，或在「设置 → 启动 → Java 路径」里手动指定。")
        End If

        report?.Invoke(0.02, "正在获取 Java 下载列表")
        Dim all = ReadAllJson()

        ' 选组件：满足 required 的最小主版本；没有明确要求时用 17（覆盖绝大多数版本）
        Dim want = If(required > 0, required, 17)
        Dim comp = PickComponent(all, want)
        If String.IsNullOrEmpty(comp.Key) Then
            Throw New Exception("Mojang 的 Java 列表里没有适合当前平台的版本（需要 Java " & want &
                                "），请在「设置 → 启动 → Java 路径」里手动指定。")
        End If
        If cancel() Then Throw New OperationCanceledException()

        Dim destDir = Path.Combine(ModJava.RuntimeDir, comp.Key)
        report?.Invoke(0.1, "正在下载 Java " & comp.Value & "（" & comp.Key & "）")
        Try
            DownloadComponent(comp, destDir, report, cancel)
        Catch ex As OperationCanceledException
            TryCleanup(destDir)
            Throw
        Catch ex As Exception
            TryCleanup(destDir)
            Throw New Exception("自动下载 Java 失败：" & ex.Message & vbCrLf &
                                "请检查网络，或在「设置 → 启动 → Java 路径」里手动指定 Java。", ex)
        End Try

        If cancel() Then
            TryCleanup(destDir)
            Throw New OperationCanceledException()
        End If

        ModJava.Invalidate()
        Dim downloaded = ModJava.Best(required)
        If downloaded Is Nothing Then
            Throw New Exception("Java 已下载到 " & destDir & "，但启动器没能识别它。" &
                                "请在「设置 → 启动 → Java 路径」里手动指定其中的 bin/java。")
        End If
        report?.Invoke(1, "Java " & downloaded.Major & " 已就绪")
        Return downloaded
    End Function

    ''' <summary>读取 all.json，镜像优先，官方兜底。</summary>
    Private Function ReadAllJson() As JsonElement
        Dim lastEx As Exception = Nothing
        For Each url In {AllJsonMirror, AllJsonOfficial}
            Try
                Dim bytes = ModDownload.GetBytes(url, 1, 25)
                Dim doc = JsonDocument.Parse(bytes)
                ' 返回克隆后的根，调用方持有期间 doc 需保持：这里直接 Return doc.RootElement.Clone()
                Return doc.RootElement.Clone()
            Catch ex As Exception
                lastEx = ex
            End Try
        Next
        Throw New Exception("无法获取 Java 下载列表：" & lastEx?.Message, lastEx)
    End Function

    ''' <summary>按平台 + 所需主版本挑一个组件（Key=组件名，Value=Java 主版本）。</summary>
    Private Function PickComponent(all As JsonElement, want As Integer) As KeyValuePair(Of String, Integer)
        Dim key = PlatformKey
        Dim platform As JsonElement
        If Not all.TryGetProperty(key, platform) OrElse platform.ValueKind <> JsonValueKind.Object Then
            Return Nothing
        End If

        Dim candidates As New List(Of KeyValuePair(Of String, Integer))
        For Each prop In platform.EnumerateObject()
            If prop.Name.Equals("minecraft-java-exe", StringComparison.OrdinalIgnoreCase) Then Continue For
            If prop.Value.ValueKind <> JsonValueKind.Array Then Continue For
            Dim first As JsonElement = Nothing
            For Each el In prop.Value.EnumerateArray()
                first = el
                Exit For
            Next
            If first.ValueKind = JsonValueKind.Null OrElse first.ValueKind = JsonValueKind.Undefined Then Continue For

            Dim major As Integer
            If Not ComponentMajor.TryGetValue(prop.Name, major) Then Continue For
            ' arm64 macOS 没有 jre-legacy(8)，老版本的 MC 1.16 及以下在本平台 Java 8 无解
            major = DetectMajor(first, major)
            If major < want Then Continue For
            candidates.Add(New KeyValuePair(Of String, Integer)(prop.Name, major))
        Next

        If candidates.Count = 0 Then Return Nothing
        ' 优先恰好满足的最小版本；再按组件名稳定排序，避免 gamma/beta 反复横跳
        candidates.Sort(Function(a, b)
                            If a.Value <> b.Value Then Return a.Value.CompareTo(b.Value)
                            Return String.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase)
                        End Function)
        ' 17 有两个组件（beta/gamma），偏 gamma（正式运行时）
        Dim gamma = candidates.FirstOrDefault(Function(c) c.Key = "java-runtime-gamma")
        If Not String.IsNullOrEmpty(gamma.Key) AndAlso gamma.Value = candidates(0).Value Then Return gamma
        Return candidates(0)
    End Function

    ''' <summary>从组件条目的 version.name 里解析主版本，解析不到用组件默认值。</summary>
    Private Function DetectMajor(entry As JsonElement, fallback As Integer) As Integer
        Try
            Dim ver As JsonElement
            If Not entry.TryGetProperty("version", ver) Then Return fallback
            Dim nm As JsonElement
            If Not ver.TryGetProperty("name", nm) OrElse nm.ValueKind <> JsonValueKind.String Then Return fallback
            Dim parts = nm.GetString().Split("."c, "u"c, "-"c, "_"c)
            If parts.Length = 0 Then Return fallback
            Dim v As Integer
            If Integer.TryParse(parts(0), v) AndAlso v > 0 Then Return v
        Catch
        End Try
        Return fallback
    End Function

    ''' <summary>下载一个组件的 manifest 及其全部文件。</summary>
    Private Sub DownloadComponent(comp As KeyValuePair(Of String, Integer), destDir As String,
                                  report As Action(Of Double, String), cancel As Func(Of Boolean))
        Dim all = ReadAllJson()
        Dim platform As JsonElement
        Dim arr As JsonElement
        If Not all.TryGetProperty(PlatformKey, platform) OrElse
           Not platform.TryGetProperty(comp.Key, arr) OrElse
           arr.ValueKind <> JsonValueKind.Array Then
            Throw New Exception("组件 " & comp.Key & " 的下载地址不可用")
        End If

        Dim entry As JsonElement = Nothing
        For Each el In arr.EnumerateArray()
            entry = el
            Exit For
        Next
        Dim manifest As JsonElement
        If Not entry.TryGetProperty("manifest", manifest) Then Throw New Exception("组件缺少 manifest 地址")
        Dim mUrl = manifest.GetProperty("url").GetString()

        ' manifest 也走镜像优先（mirror 只需替换域名）
        Dim mBytes As Byte() = Nothing
        For Each u In {mUrl, mUrl.Replace("piston-meta.mojang.com", "bmclapi2.bangbang93.com")}
            Try
                mBytes = ModDownload.GetBytes(u, 1, 25)
                Exit For
            Catch
            End Try
        Next
        If mBytes Is Nothing Then Throw New Exception("无法获取 Java 文件清单")

        Dim doc = JsonDocument.Parse(mBytes)
        Dim files As JsonElement
        If Not doc.RootElement.TryGetProperty("files", files) OrElse files.ValueKind <> JsonValueKind.Object Then
            Throw New Exception("Java 文件清单格式不正确")
        End If

        ' 先收集要下载的文件，得到总数用于进度
        Dim jobs As New List(Of (Rel As String, Url As String, Exec As Boolean))
        For Each f In files.EnumerateObject()
            Dim dl As JsonElement
            Dim raw As JsonElement
            If Not f.Value.TryGetProperty("downloads", dl) OrElse
               Not dl.TryGetProperty("raw", raw) OrElse raw.ValueKind <> JsonValueKind.Object Then Continue For
            Dim u As JsonElement
            If Not raw.TryGetProperty("url", u) OrElse u.ValueKind <> JsonValueKind.String Then Continue For
            Dim exec As Boolean = False
            Dim ex As JsonElement
            If f.Value.TryGetProperty("executable", ex) AndAlso ex.ValueKind = JsonValueKind.True Then exec = True
            jobs.Add((f.Name, u.GetString(), exec))
        Next
        If jobs.Count = 0 Then Throw New Exception("Java 文件清单为空")

        Directory.CreateDirectory(destDir)
        Dim done = 0
        For Each job In jobs
            If cancel() Then Throw New OperationCanceledException()
            Dim target = Path.Combine(destDir, job.Rel.Replace("/"c, Path.DirectorySeparatorChar))
            ' 已经存在且非 0 字节就跳过（断点续传：manifest 用 sha1 校验时这里先简单跳过）
            If File.Exists(target) AndAlso New FileInfo(target).Length > 0 Then
                done += 1
                Continue For
            End If
            Dim mirror = job.Url.Replace("piston-data.mojang.com", "bmclapi2.bangbang93.com") _
                             .Replace("piston-meta.mojang.com", "bmclapi2.bangbang93.com")
            Try
                ModDownload.DownloadWithMirror(mirror, job.Url, target, 1)
            Catch
                ' 有些小文件 mirror 没有，直接用官方再试一次
                ModDownload.DownloadFile(job.Url, target, 2)
            End Try
            If job.Exec Then TryMakeExecutable(target)
            done += 1
            report?.Invoke(0.1 + 0.85 * done / jobs.Count, "正在下载 Java 文件 " & done & "/" & jobs.Count)
        Next

        ' 有些 manifest 的可执行位不在 executable 字段，兜底把 bin/ 下的常见入口都 chmod
        For Each rel In {"bin/java", "bin/javac", "bin/jar", "bin/keytool", "bin/rmic", "bin/rmiregistry"}
            TryMakeExecutable(Path.Combine(destDir, rel.Replace("/"c, Path.DirectorySeparatorChar)))
        Next
        report?.Invoke(0.98, "Java " & comp.Value & " 下载完成，正在验证")
    End Sub

    ''' <summary>给文件加可执行位（Linux/macOS）。用 /bin/chmod，避免 P/Invoke libc 的跨平台差异。</summary>
    Private Sub TryMakeExecutable(path As String)
        Try
            If Not File.Exists(path) Then Return
            Dim psi As New System.Diagnostics.ProcessStartInfo("/bin/chmod") With {
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .RedirectStandardError = True
            }
            psi.ArgumentList.Add("+x")
            psi.ArgumentList.Add(path)
            Using p = System.Diagnostics.Process.Start(psi)
                p.WaitForExit(3000)
            End Using
        Catch
        End Try
    End Sub

    Private Sub TryCleanup(dir As String)
        Try
            If Directory.Exists(dir) Then Directory.Delete(dir, True)
        Catch
        End Try
    End Sub

End Module
