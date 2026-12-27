Public Class PageInstanceJavaWorld
    Implements IRefreshable

    '没有自定义图标时显示的默认地图图标
    Private Const DefaultMapLogo As String = "M20.5 3l-.16.03L15 5.1 9 3 3.38 4.9c-.22.07-.38.25-.38.48V21c0 .28.22.5.5.5l.16-.03L9 19.5l6 2.1 5.62-1.9c.22-.07.38-.25.38-.48V3.5c0-.28-.22-.5-.5-.5zM15 19l-6-2.11V5l6 2.11V19z"

    Private ReadOnly Property Instance As McInstance
        Get
            Return PageInstanceLeft.Instance
        End Get
    End Property

    Private Sub PageLoaded() Handles Me.Loaded
        If Instance Is Nothing OrElse Instance.IsBedrock Then Return
        AniControlEnabled += 1
        Try
            LabNote.Text = "这些地图存放在当前版本的 saves 文件夹中，只对该版本生效（若开启版本隔离则与其他版本相互独立）。" & vbCrLf &
                           "可以导入 .zip 地图压缩包或包含 level.dat 的地图文件夹，导入后进入游戏在「世界」列表里就能看到；地图图标取自 level.dat 中的 Icon 数据。"
        Finally
            AniControlEnabled -= 1
        End Try
        ReloadList()
    End Sub

    Public Sub ReloadList()
        If Instance Is Nothing OrElse Instance.IsBedrock Then Return
        Dim TargetInstance = Instance
        RunInNewThread(
            Sub()
                Try
                    Dim Items = ModJavaWorld.JavaWorldList(TargetInstance)
                    RunInUi(Sub() RenderList(Items))
                Catch ex As Exception
                    Logger.Error(ex, "加载 Java 版地图列表失败")
                    RunInUi(Sub() Hint("加载地图列表失败：" & ex.Message, HintType.Red))
                End Try
            End Sub, "Java World List")
    End Sub

    Private Sub RenderList(Items As List(Of ModJavaWorld.JavaWorldInfo))
        PanList.Children.Clear()
        If Not Items.Any Then
            PanListBack.Visibility = Visibility.Collapsed
            PanEmpty.Visibility = Visibility.Visible
            Return
        End If
        PanEmpty.Visibility = Visibility.Collapsed
        PanListBack.Visibility = Visibility.Visible
        For Each World In Items
            Dim InfoText As New List(Of String) From {FormatSize(World.Size)}
            If World.Modified > New Date(2000, 1, 1) Then InfoText.Add("最后游玩 " & World.Modified.ToString("yyyy-MM-dd HH:mm"))
            If World.Name <> World.FolderName Then InfoText.Add(World.FolderName)
            Dim Item As New MyListItem With {
                .Title = World.Name,
                .Info = String.Join(" · ", InfoText),
                .Type = MyListItem.CheckType.Clickable,
                .Height = 48,
                .Logo = If(World.Icon, DefaultMapLogo)
            }
            Dim Target As ModJavaWorld.JavaWorldInfo = World
            Dim BtnDel As New MyIconButton With {.Logo = Logo.IconButtonDelete, .LogoScale = 1.1, .Height = 24, .Width = 24, .ToolTip = "删除地图"}
            AddHandler BtnDel.Click, Sub() DeleteWorld(Target)
            Dim BtnOpenFolder As New MyIconButton With {.Logo = Logo.IconButtonOpen, .LogoScale = 1.1, .Height = 24, .Width = 24, .ToolTip = "打开文件夹"}
            AddHandler BtnOpenFolder.Click, Sub() OpenWorldFolder(Target)
            Item.Buttons = {BtnDel, BtnOpenFolder}
            AddHandler Item.Click, Sub()
                                       Dim Msg As String = $"地图：{Target.Name}" & vbCrLf &
                                                           $"大小：{FormatSize(Target.Size)}" & If(Target.Modified > New Date(2000, 1, 1),
                                                                                              "，最后游玩：" & Target.Modified.ToString("yyyy-MM-dd HH:mm"), "") & vbCrLf & vbCrLf &
                                                           "你可以打开它所在的文件夹，或者把它从游戏里删除。"
                                       Select Case MyMsgBox(Msg, "地图操作", "打开文件夹", "删除", "取消")
                                           Case 1
                                               OpenWorldFolder(Target)
                                           Case 2
                                               DeleteWorld(Target)
                                       End Select
                                   End Sub
            PanList.Children.Add(Item)
        Next
    End Sub

    Private Shared Function FormatSize(Size As Long) As String
        If Size >= 1024L * 1024L Then Return (Size / 1024.0 / 1024.0).ToString("0.0") & " MB"
        If Size >= 1024 Then Return (Size / 1024.0).ToString("0") & " KB"
        Return Size & " B"
    End Function

    Private Sub OpenWorldFolder(World As ModJavaWorld.JavaWorldInfo)
        Try
            StartProcess("explorer.exe", """" & World.Path & """")
        Catch ex As Exception
            Logger.Error(ex, "打开地图文件夹失败")
            Hint("打开文件夹失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub DeleteWorld(World As ModJavaWorld.JavaWorldInfo)
        If MyMsgBox($"确定要删除地图「{World.Name}」吗？" & vbCrLf & vbCrLf &
                    "地图文件会从当前版本的 saves 文件夹中彻底删除，无法恢复。", "删除地图", "删除", "取消", IsWarn:=True) <> 1 Then Return
        Try
            ModJavaWorld.JavaWorldDelete(World, Instance)
            Hint("已删除 " & World.Name, HintType.Green)
        Catch ex As Exception
            Logger.Error(ex, "删除 Java 版地图失败")
            Hint("删除失败：" & ex.Message, HintType.Red)
        End Try
        ReloadList()
    End Sub

    Private Sub BtnOpen_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnOpen.Click, BtnHintOpen.Click
        Try
            Dim Folder = ModJavaWorld.JavaWorldFolder(Instance)
            If Not DirectoryUtils.Exists(Folder) Then Directory.CreateDirectory(Folder)
            StartProcess("explorer.exe", """" & Folder.TrimEnd("\"c) & """")
        Catch ex As Exception
            Logger.Error(ex, "打开 Java 版地图文件夹失败")
            Hint("打开文件夹失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnImport_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnImport.Click, BtnHintImport.Click
        Dim Files = Dialogs.SelectFile("选择要导入的 Java 版地图", True,
                                       filter:={({"zip"}, "Java 版地图压缩包 (.zip)")})
        If Files Is Nothing OrElse Not Files.Any Then Return
        Hint("正在导入地图……", HintType.Blue)
        Dim FileList As String() = Files.ToArray()
        Dim TargetInstance = Instance
        RunInNewThread(
            Sub()
                Dim Result = ModJavaWorld.JavaWorldImportArchives(FileList, TargetInstance)
                RunInUi(
                    Sub()
                        If Result.Failed = 0 Then
                            Hint($"已导入 {Result.Imported} 个地图，进入游戏后在「世界」列表里就能看到。", HintType.Green)
                        Else
                            Hint($"导入完成：成功 {Result.Imported} 个，失败 {Result.Failed} 个（详见日志）。", HintType.Red)
                        End If
                        ReloadList()
                    End Sub)
            End Sub, "Java World Import")
    End Sub

    Private Sub BtnImportFolder_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnImportFolder.Click, BtnHintImportFolder.Click
        Dim Folders = Dialogs.SelectFolder("选择要导入的地图文件夹（需包含 level.dat）", True)
        If Folders Is Nothing OrElse Not Folders.Any Then Return
        Hint("正在导入地图……", HintType.Blue)
        Dim FolderList As String() = Folders.ToArray()
        Dim TargetInstance = Instance
        RunInNewThread(
            Sub()
                Dim Result = ModJavaWorld.JavaWorldImportFolders(FolderList, TargetInstance)
                RunInUi(
                    Sub()
                        If Result.Failed = 0 Then
                            Hint($"已导入 {Result.Imported} 个地图，进入游戏后在「世界」列表里就能看到。", HintType.Green)
                        Else
                            Hint($"导入完成：成功 {Result.Imported} 个，失败 {Result.Failed} 个（详见日志）。", HintType.Red)
                        End If
                        ReloadList()
                    End Sub)
            End Sub, "Java World Folder Import")
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        ReloadList()
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        ReloadList()
    End Sub

End Class
