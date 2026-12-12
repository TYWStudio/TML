Imports System.IO

''' <summary>
''' 路径约定（对应 Windows 版 ModBase / Path）。平台差异从 ModPlatform 取：
''' Linux 走 XDG（~/.local/share、~/.minecraft），
''' macOS 走 Apple 惯例（~/Library/Application Support/TYWLauncher、.../minecraft）。
''' </summary>
Public Module ModPaths

    Private ReadOnly Home As String = ModPlatform.Home

    ''' <summary>启动器数据目录。</summary>
    Public ReadOnly Root As String =
        If(Environment.GetEnvironmentVariable("TYW_DATA_DIR"),
           If(ModPlatform.IsMac,
              Path.Combine(Home, "Library", "Application Support", "TYWLauncher"),
              Path.Combine(Home, ".local", "share", "TYWLauncher")))

    Private _mcFolder As String = Nothing

    ''' <summary>默认游戏目录：与原版启动器一致，可用 TYW_MC_DIR 覆盖。</summary>
    Public ReadOnly Property DefaultMcFolder As String
        Get
            Dim env = Environment.GetEnvironmentVariable("TYW_MC_DIR")
            If Not String.IsNullOrWhiteSpace(env) Then Return TrimSlash(Path.GetFullPath(env))
            Return TrimSlash(If(ModPlatform.IsMac,
                                Path.Combine(Home, "Library", "Application Support", "minecraft"),
                                Path.Combine(Home, ".minecraft")))
        End Get
    End Property

    ''' <summary>
    ''' 当前游戏目录（对应 Windows 版 McFolderSelected）。可以在「版本选择 → 游戏文件夹」或
    ''' 「设置 → 启动 → 游戏目录」里改到任意位置，改完下载 / 启动 / 版本扫描立刻生效。
    ''' </summary>
    Public Property McFolder As String
        Get
            If _mcFolder Is Nothing Then
                Dim saved = ModSettings.GetString("GameDirectory", "")
                If String.IsNullOrWhiteSpace(saved) OrElse Not Directory.Exists(saved) Then saved = DefaultMcFolder
                _mcFolder = TrimSlash(saved)
            End If
            Return _mcFolder
        End Get
        Set(value As String)
            If String.IsNullOrWhiteSpace(value) Then
                ResetMcFolder()
                Return
            End If
            Dim full = TrimSlash(Path.GetFullPath(value))
            Directory.CreateDirectory(full)
            _mcFolder = full
            ModSettings.SetValue("GameDirectory", full)
            ModSettings.Save()
        End Set
    End Property

    ''' <summary>恢复默认 .minecraft 目录。</summary>
    Public Sub ResetMcFolder()
        _mcFolder = DefaultMcFolderValue()
        ModSettings.SetValue("GameDirectory", "")
        ModSettings.Save()
    End Sub

    Private Function DefaultMcFolderValue() As String
        Return DefaultMcFolder
    End Function

    Private Function TrimSlash(folderPath As String) As String
        Return folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
    End Function

    Public ReadOnly LogDir As String = Path.Combine(Root, "Log")
    Public ReadOnly CacheDir As String = Path.Combine(Root, "Cache")
    Public ReadOnly TempDir As String = Path.Combine(Root, "Temp")

    Public ReadOnly LogFile As String = Path.Combine(LogDir, "TYWLauncher.log")
    Public ReadOnly SettingFile As String = Path.Combine(Root, "setup.ini")

    Public Sub EnsureAll()
        For Each d In {Root, LogDir, CacheDir, TempDir}
            Try
                If Not Directory.Exists(d) Then Directory.CreateDirectory(d)
            Catch
            End Try
        Next
    End Sub

End Module
