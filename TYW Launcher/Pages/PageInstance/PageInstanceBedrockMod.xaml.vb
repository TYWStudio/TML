Public Class PageInstanceBedrockMod
    Implements IRefreshable

    Private ReadOnly Property Instance As McInstance
        Get
            Return PageInstanceLeft.Instance
        End Get
    End Property

    Private Sub PageLoaded() Handles Me.Loaded
        ReloadList()
    End Sub

    Public Sub ReloadList()
        Dim Target = Instance
        If Target Is Nothing OrElse Not Target.IsBedrock Then Return
        RunInNewThread(
            Sub()
                Try
                    Dim Items = ModBedrockMod.BedrockModList(Target)
                    Dim LoaderVer = ModBedrockMod.BedrockLeviLaminaVersion(Target)
                    RunInUi(Sub() RenderList(Items, LoaderVer))
                Catch ex As Exception
                    Logger.Error(ex, "加载基岩版模组列表失败")
                    RunInUi(Sub() Hint("加载模组列表失败：" & ex.Message, HintType.Red))
                End Try
            End Sub, "Bedrock Mod List")
    End Sub

    Private Sub RenderList(Items As List(Of ModBedrockMod.BedrockModInfo), LoaderVer As String)
        If LabLoaderStatus IsNot Nothing Then
            LabLoaderStatus.Text = If(LoaderVer = "", "LeviLamina：未安装（点击上方「安装 LeviLamina」或从官方下载 zip/dll 后点「导入模组」）",
                                      "LeviLamina：已安装 " & LoaderVer)
        End If
        If LabNote IsNot Nothing Then
            LabNote.Text = "模组目录：" & ModBedrockMod.BedrockModFolder(Instance) & vbCrLf &
                           "所有模组仅属于当前版本实例，与其它基岩版版本互不干扰；禁用时只把 manifest.json 改名为 manifest.json.close，文件不会丢失。"
        End If
        PanList.Children.Clear()
        If Not Items.Any Then
            PanListBack.Visibility = Visibility.Collapsed
            PanEmpty.Visibility = Visibility.Visible
            Return
        End If
        PanEmpty.Visibility = Visibility.Collapsed
        PanListBack.Visibility = Visibility.Visible
        For Each Info In Items
            Dim Target As ModBedrockMod.BedrockModInfo = Info
            Dim InfoParts As New List(Of String)
            If Target.Version <> "" Then InfoParts.Add(Target.Version)
            If Target.Type <> "" Then InfoParts.Add(Target.Type)
            If Target.Source = "file" Then
                InfoParts.Add("待导入")
            ElseIf Not Target.Enabled Then
                InfoParts.Add("已禁用")
            End If
            If Not String.IsNullOrEmpty(Target.Entry) Then InfoParts.Add(Target.Entry)
            Dim Item As New MyListItem With {
                .Title = Target.Name,
                .Info = String.Join(" · ", InfoParts),
                .Type = MyListItem.CheckType.Clickable,
                .Height = 46,
                .IsScaleAnimationEnabled = False}
            If Not String.IsNullOrEmpty(Target.Description) Then Item.ToolTip = Target.Description
            If Target.Source <> "file" Then
                Dim BtnToggle As New MyIconButton With {.Logo = Logo.IconButtonCheck, .LogoScale = 1.0,
                    .Height = 24, .Width = 24, .ToolTip = If(Target.Enabled, "禁用模组", "启用模组")}
                AddHandler BtnToggle.Click, Sub() ToggleMod(Target)
                Dim BtnDel As New MyIconButton With {.Logo = Logo.IconButtonDelete, .LogoScale = 1.1,
                    .Height = 24, .Width = 24, .ToolTip = "删除模组"}
                AddHandler BtnDel.Click, Sub() DeleteMod(Target)
                Item.Buttons = {BtnToggle, BtnDel}
            Else
                Dim BtnImport As New MyIconButton With {.Logo = Logo.IconButtonSave, .LogoScale = 1.05,
                    .Height = 24, .Width = 24, .ToolTip = "导入这个文件"}
                AddHandler BtnImport.Click, Sub() ImportMod({Target.Path})
                Item.Buttons = {BtnImport}
            End If
            PanList.Children.Add(Item)
        Next
    End Sub

    Private Sub ToggleMod(Info As ModBedrockMod.BedrockModInfo)
        Try
            ModBedrockMod.BedrockModToggle(Instance, Info)
            Hint($"已{If(Info.Enabled, "禁用", "启用")}模组「{Info.Name}」", HintType.Green)
        Catch ex As Exception
            Logger.Error(ex, "切换模组状态失败")
            Hint("操作失败：" & ex.Message, HintType.Red)
        End Try
        ReloadList()
    End Sub

    Private Sub DeleteMod(Info As ModBedrockMod.BedrockModInfo)
        If MyMsgBox($"确定要删除模组「{Info.Name}」吗？" & vbCrLf & vbCrLf & "对应的模组文件夹会被移除，不可撤销。",
                    "删除模组", "删除", "取消", IsWarn:=True) <> 1 Then Return
        Try
            ModBedrockMod.BedrockModDelete(Instance, Info)
            Hint("已删除 " & Info.Name, HintType.Green)
        Catch ex As Exception
            Logger.Error(ex, "删除基岩版模组失败")
            Hint("删除失败：" & ex.Message, HintType.Red)
        End Try
        ReloadList()
    End Sub

    Private Sub ImportMod(Files As IEnumerable(Of String))
        Dim Target = Instance
        If Target Is Nothing OrElse Not Target.IsBedrock OrElse Files Is Nothing Then Return
        Dim FileList As String() = Files.ToArray()
        Hint("正在导入基岩版模组……", HintType.Blue)
        RunInNewThread(
            Sub()
                Try
                    Dim Result = ModBedrockMod.BedrockModImport(Target, FileList)
                    RunInUi(
                        Sub()
                            If Result.Failed = 0 Then
                                Hint($"已导入 {Result.Imported} 个模组。", HintType.Green)
                            Else
                                Hint($"导入完成：成功 {Result.Imported} 个，失败 {Result.Failed} 个。" &
                                     If(Result.Message = "", "", vbCrLf & Result.Message), HintType.Red)
                            End If
                            ReloadList()
                        End Sub)
                Catch ex As Exception
                    Logger.Error(ex, "导入基岩版模组失败")
                    RunInUi(Sub() Hint("导入失败：" & ex.Message, HintType.Red))
                End Try
            End Sub, "Bedrock Mod Import")
    End Sub

    Private Sub BtnImport_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnImport.Click, BtnHintImport.Click
        Dim Files = Dialogs.SelectFile("选择基岩版模组（.mcmod / .zip / .dll / .lip / lip.toml）", True,
                                       filter:={({"mcmod", "zip", "dll", "lip", "toml"}, "基岩版模组文件")})
        If Files Is Nothing OrElse Not Files.Any Then Return
        ImportMod(Files)
    End Sub

    Private Sub BtnLeviLamina_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnLeviLamina.Click, BtnHintLoader.Click
        Dim Choice As Integer = MyMsgBox("将把 LeviLamina 安装到当前版本的 mods\LeviLamina 目录。" & vbCrLf & vbCrLf &
                                         "· 点「在线安装」从 LeviLamina 官方 Release 下载适配 Windows x64 的最新版" & vbCrLf &
                                         "· 若已手动下载 LeviLamina 的 zip 或 dll，可点「选择本地文件」",
                                         "安装 LeviLamina", "在线安装", "选择本地文件", "取消")
        If Choice = 3 Then Return
        Dim Target = Instance
        If Target Is Nothing Then Return
        Dim LocalFile As String = ""
        If Choice = 2 Then
            Dim Picked = Dialogs.SelectFile("选择 LeviLamina 的 zip 或 dll", False,
                                            filter:={({"zip", "dll"}, "LeviLamina 安装包")})
            If String.IsNullOrEmpty(Picked) Then Return
            LocalFile = Picked
        End If
        Hint("正在安装 LeviLamina……", HintType.Blue)
        RunInNewThread(
            Sub()
                Try
                    ModBedrockMod.BedrockLeviLaminaInstall(Target, LocalFile)
                    RunInUi(
                        Sub()
                            Hint("LeviLamina 已安装到当前版本！", HintType.Green)
                            ReloadList()
                        End Sub)
                Catch ex As Exception
                    Logger.Error(ex, "安装 LeviLamina 失败")
                    RunInUi(Sub() Hint("安装 LeviLamina 失败：" & ex.Message, HintType.Red))
                End Try
            End Sub, "Bedrock LeviLamina Install")
    End Sub

    Private Sub BtnOpen_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnOpen.Click
        Try
            Dim Folder As String = ModBedrockMod.BedrockModFolder(Instance)
            If Not DirectoryUtils.Exists(Folder) Then Directory.CreateDirectory(Folder)
            StartProcess("explorer.exe", """" & Folder.TrimEnd("\"c) & """")
        Catch ex As Exception
            Logger.Error(ex, "打开基岩版模组文件夹失败")
            Hint("打开文件夹失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        ReloadList()
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        ReloadList()
    End Sub

End Class
