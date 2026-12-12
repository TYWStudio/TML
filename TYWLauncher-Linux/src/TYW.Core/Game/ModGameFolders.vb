Imports System.IO

''' <summary>一个 Minecraft 游戏文件夹（对应 Windows 版 PageSelectLeft 的 McFolder）。</summary>
Public Class GameFolderItem
    Public Property Name As String = ""
    Public Property Path As String = ""
    Public Property IsDefault As Boolean = False

    Public ReadOnly Property Display As String
        Get
            Return If(IsDefault, Name & "（默认）", Name)
        End Get
    End Property
End Class

''' <summary>
''' 游戏文件夹列表。对应 Windows 版 Settings("LaunchFolders") 与 McFolderSelected：
''' 默认 .minecraft 始终在列表首位，自定义文件夹以「名称&gt;路径|名称&gt;路径」存在设置里。
''' 切换时同时写入 ModPaths.McFolder，所有下载 / 启动 / 版本扫描立刻生效。
''' </summary>
Public Module ModGameFolders

    Private Const KeyFolders As String = "LaunchFolders"
    Private Const KeySelected As String = "GameDirectory"

    Public Function Current() As String
        Return ModPaths.McFolder
    End Function

    Public Sub SelectFolder(path As String)
        ModPaths.McFolder = path
    End Sub

    Public Sub ResetToDefault()
        ModPaths.ResetMcFolder()
    End Sub

    ''' <summary>列出默认文件夹与所有已添加的自定义文件夹。</summary>
    Public Function ListFolders() As List(Of GameFolderItem)
        Dim result As New List(Of GameFolderItem)
        Dim def = ModPaths.DefaultMcFolder
        result.Add(New GameFolderItem With {
            .Name = "默认 .minecraft",
            .Path = def,
            .IsDefault = True
        })
        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {Normalize(def)}
        For Each entry In SplitEntries(ModSettings.GetString(KeyFolders, ""))
            Dim sep = entry.IndexOf(">"c)
            If sep <= 0 Then Continue For
            Dim name = entry.Substring(0, sep).Trim
            Dim path = entry.Substring(sep + 1).Trim
            If name = "" OrElse path = "" Then Continue For
            path = Normalize(path)
            If Not seen.Add(path) Then Continue For
            ' 文件夹被删掉时也保留在列表里，方便用户重新建一个再继续用
            result.Add(New GameFolderItem With {.Name = name, .Path = path})
        Next
        Return result
    End Function

    ''' <summary>添加一个已有文件夹并立即切换过去。返回是否添加成功。</summary>
    Public Function AddFolder(path As String, name As String) As Boolean
        If String.IsNullOrWhiteSpace(path) Then Return False
        path = Normalize(path)
        If String.IsNullOrWhiteSpace(name) Then name = SuggestName(path)
        name = name.Replace(">", "").Replace("|", "").Trim
        If name = "" Then name = SuggestName(path)

        Dim entries = SplitEntries(ModSettings.GetString(KeyFolders, ""))
        For i = 0 To entries.Count - 1
            Dim sep = entries(i).IndexOf(">"c)
            If sep <= 0 Then Continue For
            If String.Equals(Normalize(entries(i).Substring(sep + 1).Trim), path, StringComparison.OrdinalIgnoreCase) Then
                entries(i) = name & ">" & path
                SaveEntries(entries)
                ModPaths.McFolder = path
                Return True
            End If
        Next
        entries.Add(name & ">" & path)
        SaveEntries(entries)
        ModPaths.McFolder = path
        Return True
    End Function

    Public Sub RemoveFolder(path As String)
        path = Normalize(path)
        Dim entries = SplitEntries(ModSettings.GetString(KeyFolders, ""))
        Dim kept = entries.Where(Function(e)
                                     Dim sep = e.IndexOf(">"c)
                                     Return sep <= 0 OrElse Not String.Equals(Normalize(e.Substring(sep + 1).Trim), path, StringComparison.OrdinalIgnoreCase)
                                 End Function).ToList
        SaveEntries(kept)
        If String.Equals(Normalize(ModPaths.McFolder), path, StringComparison.OrdinalIgnoreCase) Then
            ModPaths.ResetMcFolder()
        End If
    End Sub

    Public Sub RenameFolder(path As String, name As String)
        path = Normalize(path)
        name = If(name, "").Replace(">", "").Replace("|", "").Trim
        If name = "" Then Return
        Dim entries = SplitEntries(ModSettings.GetString(KeyFolders, ""))
        For i = 0 To entries.Count - 1
            Dim sep = entries(i).IndexOf(">"c)
            If sep <= 0 Then Continue For
            If String.Equals(Normalize(entries(i).Substring(sep + 1).Trim), path, StringComparison.OrdinalIgnoreCase) Then
                entries(i) = name & ">" & path
                Exit For
            End If
        Next
        SaveEntries(entries)
    End Sub

    Public Function DisplayNameOf(folderPath As String) As String
        Dim hit = ListFolders().FirstOrDefault(Function(f) String.Equals(f.Path, Normalize(folderPath), StringComparison.OrdinalIgnoreCase))
        If hit Is Nothing Then Return ""
        Return hit.Name
    End Function

    ''' <summary>在当前位置新建一个 .minecraft 文件夹并加入列表。</summary>
    Public Function CreateDefaultFolder(parent As String) As String
        Dim folderPath As String = Path.Combine(parent, ".minecraft")
        Directory.CreateDirectory(Path.Combine(folderPath, "versions"))
        ModGameFolders.AddFolder(folderPath, ".minecraft")
        Return folderPath
    End Function

    Private Function SplitEntries(raw As String) As List(Of String)
        If String.IsNullOrWhiteSpace(raw) Then Return New List(Of String)
        Return raw.Split("|"c).Where(Function(s) Not String.IsNullOrWhiteSpace(s)).Select(Function(s) s.Trim).ToList
    End Function

    Private Sub SaveEntries(entries As List(Of String))
        ModSettings.SetValue(KeyFolders, String.Join("|", entries))
        ModSettings.Save()
    End Sub

    Private Function Normalize(folderPath As String) As String
        Try
            Return Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
        Catch
            Return If(folderPath, "").TrimEnd("/"c, "\"c)
        End Try
    End Function

    Private Function SuggestName(folderPath As String) As String
        Dim full = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
        Dim leaf = Path.GetFileName(full)
        If String.Equals(leaf, ".minecraft", StringComparison.OrdinalIgnoreCase) Then
            leaf = Path.GetFileName(Path.GetDirectoryName(full))
        End If
        If String.IsNullOrWhiteSpace(leaf) Then leaf = "Minecraft"
        If leaf.Length > 30 Then leaf = leaf.Substring(0, 30)
        Return leaf
    End Function

End Module
