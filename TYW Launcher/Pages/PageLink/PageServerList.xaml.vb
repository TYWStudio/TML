Public Class PageServerList
    Implements IRefreshable

    ''' <summary>打开本页时显式指定的版本（版本设置页传入）；为空时回退到主页选中版本。</summary>
    Public Property TargetInstance As McInstance = Nothing

    Private ReadOnly Property SelectedMcInstance As McInstance
        Get
            If TargetInstance IsNot Nothing Then Return TargetInstance
            '在版本设置中打开服务器列表时，以当前正在设置的版本为准；否则使用主页选中的版本
            If FrmMain IsNot Nothing AndAlso FrmMain.PageCurrent.Page = FormMain.PageType.InstanceSetup AndAlso PageInstanceLeft.Instance IsNot Nothing Then
                Return PageInstanceLeft.Instance
            End If
            If McInstanceSelected IsNot Nothing Then Return McInstanceSelected
            Return PageInstanceLeft.Instance
        End Get
    End Property

    Private Sub PageLoaded() Handles Me.Loaded
        ReloadList()
    End Sub

    Private AllServers As New List(Of ServerEntry)
    Private DataStore As ServerListStore = New ServerListStore()
    Private ReadOnly LatencyMap As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)

    ''' <summary>顶部说明：明确当前版本、版本隔离状态与实际读写的 servers.dat 路径。</summary>
    Private Sub UpdateNote()
        If LabNote Is Nothing Then Return
        Dim Inst = SelectedMcInstance
        If Inst IsNot Nothing AndAlso Inst.IsBedrock Then
            LabNote.Text = $"当前版本：{Inst.Name}｜渠道：{If(Inst.BedrockChannel = "preview", "预览版", "正式版")}（{If(Inst.BedrockBuildType, "UWP")}）｜读取文件：{ModServerList.ServerListDatPath(Inst)}" & vbCrLf &
                           "此列表直接读写基岩版对应玩家档案 / com.mojang 的 server_list.json（默认端口 19132）。点「打开」会切回主页、启动基岩版并自动复制服务器地址；进入游戏后在服务器页粘贴地址即可连接。"
            Return
        End If
        Dim Head As String = ""
        If Inst IsNot Nothing Then
            Dim Indie As Boolean = PathUtils.IsSame(Inst.PathIndie, Inst.PathVersion)
            Head = $"当前版本：{Inst.Name}｜版本隔离：{If(Indie, "已开启", "未开启")}｜读取文件：{ModServerList.ServerListDatPath(Inst)}" & vbCrLf
        End If
        LabNote.Text = Head & "此列表直接读写该版本对应的 Minecraft servers.dat（不是启动器另存的一份列表）。点击「打开」会切回主页、启动当前版本并自动加入服务器；设为默认后，平时点「启动游戏」也会自动连入（版本设置里的「自动进入服务器」优先级更高）。"
    End Sub

    Public Sub ReloadList()
        Dim Inst = SelectedMcInstance
        Dim Store = ModServerList.ServerListLoad(Inst)
        RunInUi(Sub()
                    UpdateNote()
                    DataStore = Store
                    AllServers = Store.Servers
                    RenderFilteredList()
                End Sub)
    End Sub

    Private Sub RenderFilteredList()
        PanList.Children.Clear()
        Dim Keyword As String = If(TextSearch IsNot Nothing, TextSearch.Text, "")
        Dim Items = AllServers.Where(Function(s) ServerMatches(s, Keyword)).ToList()
        Dim HideManage As Boolean = (AllServers.Count = 0 AndAlso String.IsNullOrWhiteSpace(Keyword))
        PanManage.Visibility = If(HideManage, Visibility.Collapsed, Visibility.Visible)
        If Not Items.Any Then
            PanListBack.Visibility = Visibility.Collapsed
            LabNote.Visibility = Visibility.Collapsed
            PanEmpty.Visibility = Visibility.Visible
            LabEmptyTitle.Text = If(String.IsNullOrWhiteSpace(Keyword), "尚未添加服务器", "没有找到匹配的服务器")
            LabEmptyDesc.Text = If(String.IsNullOrWhiteSpace(Keyword),
                                   "添加你常玩的 Minecraft 服务器，点「打开」即可启动游戏并自动加入；把某个服务器设为默认后，平时直接点「启动游戏」也会自动连进去。",
                                   "试试其他关键词，或清空搜索框以显示全部服务器。搜索范围包括名称、地址、版本与备注。")
            LabSearchCount.Text = If(AllServers.Count = 0, "", $"0 / {AllServers.Count}")
            Return
        End If
        PanEmpty.Visibility = Visibility.Collapsed
        PanListBack.Visibility = Visibility.Visible
        LabNote.Visibility = Visibility.Visible
        LabSearchCount.Text = If(String.IsNullOrWhiteSpace(Keyword), $"共 {AllServers.Count} 个服务器", $"匹配 {Items.Count} / {AllServers.Count} 个服务器")
        For Each Server In Items
            Dim Target As ServerEntry = Server
            Dim Info As New List(Of String) From {Target.Address}
            If Not String.IsNullOrWhiteSpace(Target.Version) Then Info.Add(Target.Version)
            If Not String.IsNullOrWhiteSpace(Target.Description) Then Info.Add(Target.Description)
            If DataStore.AutoJoinId = Target.Id Then Info.Add("默认自动加入")
            If LatencyMap.ContainsKey(Target.Id) Then
                Dim Ms = LatencyMap(Target.Id)
                Info.Add(If(Ms >= 0, $"延迟 {Ms} ms", "无法连接"))
            End If
            Dim Item As New MyListItem With {
                .Title = Target.Name,
                .Info = String.Join(" · ", Info),
                .Type = MyListItem.CheckType.Clickable,
                .Height = 52,
                .Logo = Logo.IconButtonServer
            }
            Dim BtnPlay As New MyIconButton With {.Logo = PlayLogo, .LogoScale = 1.0, .Height = 24, .Width = 24, .ToolTip = "打开：启动游戏并自动加入此服务器"}
            AddHandler BtnPlay.Click, Sub() LaunchServer(Target)
            Dim BtnCopy As New MyIconButton With {.Logo = Logo.IconButtonSave, .LogoScale = 1.05, .Height = 24, .Width = 24, .ToolTip = "复制服务器地址"}
            AddHandler BtnCopy.Click, Sub()
                                          ClipboardSet(Target.Address, False)
                                          Hint("已复制服务器地址！", HintType.Green)
                                      End Sub
            Dim BtnDefault As New MyIconButton With {.Logo = Logo.IconButtonCheck, .LogoScale = 1.0, .Height = 24, .Width = 24,
                                                     .ToolTip = If(DataStore.AutoJoinId = Target.Id, "取消默认自动加入", "设为默认（启动游戏自动加入）")}
            AddHandler BtnDefault.Click, Sub() SetDefault(Target)
            Dim BtnEdit As New MyIconButton With {.Logo = Logo.IconButtonEdit, .LogoScale = 1.05, .Height = 24, .Width = 24, .ToolTip = "编辑服务器"}
            AddHandler BtnEdit.Click, Sub() AddOrEditServer(Target)
            Dim BtnDel As New MyIconButton With {.Logo = Logo.IconButtonDelete, .LogoScale = 1.1, .Height = 24, .Width = 24, .ToolTip = "删除服务器"}
            AddHandler BtnDel.Click, Sub() DeleteServer(Target)
            Item.Buttons = {BtnPlay, BtnCopy, BtnDefault, BtnEdit, BtnDel}
            AddHandler Item.Click, Sub(SenderObj, ClickArgs)
                                       Dim Hit As System.Windows.DependencyObject = Item.InputHitTest(ClickArgs.GetPosition(Item))
                                       While Hit IsNot Nothing
                                           If TypeOf Hit Is MyIconButton Then Return
                                           Hit = System.Windows.Media.VisualTreeHelper.GetParent(Hit)
                                       End While
                                       Dim Msg As String = $"服务器：{Target.Name}" & vbCrLf &
                                                           $"地址：{Target.Address}" &
                                                           If(String.IsNullOrWhiteSpace(Target.Version), "", vbCrLf & $"版本：{Target.Version}") &
                                                           If(String.IsNullOrWhiteSpace(Target.Description), "", vbCrLf & $"备注：{Target.Description}") & vbCrLf & vbCrLf &
                                                           "点击「打开」将启动 Minecraft 并自动加入该服务器。"
                                       Select Case MyMsgBox(Msg, "服务器操作", "打开", "设为默认", "取消")
                                           Case 1
                                               LaunchServer(Target)
                                           Case 2
                                               SetDefault(Target)
                                       End Select
                                   End Sub
            PanList.Children.Add(Item)
        Next
    End Sub

    Private Const PlayLogo As String = "M256 128L896 512 256 896Z"

    Private Shared Function ServerMatches(Server As ServerEntry, Keyword As String) As Boolean
        If String.IsNullOrWhiteSpace(Keyword) Then Return True
        Dim Terms = Keyword.ToLowerInvariant.Split({" "c}, StringSplitOptions.RemoveEmptyEntries)
        Dim Text = $"{Server.Name} {Server.Address} {Server.Version} {Server.Description}".ToLowerInvariant()
        Return Terms.All(Function(t) Text.Contains(t))
    End Function

    Private Sub TextSearch_TextChanged(sender As Object, e As System.Windows.Controls.TextChangedEventArgs) Handles TextSearch.TextChanged
        RenderFilteredList()
    End Sub

    ''' <summary>启动当前选中的 Java 版 Minecraft 并自动加入指定服务器。</summary>
    Private Sub LaunchServer(Server As ServerEntry)
        If Server Is Nothing Then Return
        Dim Instance = SelectedMcInstance
        If Instance Is Nothing Then
            Hint("请先在启动页选择一个 Minecraft 版本！", HintType.Red)
            Return
        End If
        If Instance.IsBedrock Then
            Hint($"正在启动 {Instance.Name} 并准备加入「{Server.Name}」（{Server.Address}）……", HintType.Blue)
            McLaunchStart(New McLaunchOptions With {
                .Instance = Instance,
                .ServerIp = Server.Address
            })
            Return
        End If
        Hint($"正在启动 {Instance.Name} 并加入「{Server.Name}」（{Server.Address}）……", HintType.Blue)
        McLaunchStart(New McLaunchOptions With {
            .Instance = Instance,
            .ServerIp = Server.Address
        })
    End Sub

    Private Sub SetDefault(Server As ServerEntry)
        If Server Is Nothing Then Return
        Dim Store = ModServerList.ServerListLoad(SelectedMcInstance)
        Dim Cancel As Boolean = (Store.AutoJoinId = Server.Id)
        Store.AutoJoinId = If(Cancel, "", Server.Id)
        ModServerList.ServerListSave(Store, SelectedMcInstance)
        '同步当前版本的「自动进入服务器」设置，避免旧值覆盖默认服务器
        Dim Instance = SelectedMcInstance
        If Instance IsNot Nothing AndAlso Not Instance.IsBedrock Then
            Settings.Set("VersionServerEnter", If(Cancel, "", Server.Address), Instance)
        End If
        DataStore = Store
        AllServers = Store.Servers
        RenderFilteredList()
        Hint(If(Cancel, $"已取消「{Server.Name}」的默认自动加入", $"已将「{Server.Name}」设为默认，启动游戏时自动加入"), HintType.Green)
    End Sub

    Private Sub AddOrEditServer(Server As ServerEntry)
        Dim IsEdit As Boolean = (Server IsNot Nothing)
        Dim OldName As String = If(IsEdit, Server.Name, "")
        Dim OldAddress As String = If(IsEdit, Server.Address, "")
        Dim OldVersion As String = If(IsEdit, Server.Version, "")
        Dim OldDesc As String = If(IsEdit, Server.Description, "")

        Dim Name = MyMsgBoxInput("服务器名称", "给这个服务器起个好记的名字。", OldName, HintText:="例如：我的生存服")
        If Name Is Nothing Then Return
        Name = Name.Trim()
        If Name = "" Then Hint("服务器名称不能为空！", HintType.Red) : Return

        Dim IsBedrock As Boolean = SelectedMcInstance IsNot Nothing AndAlso SelectedMcInstance.IsBedrock
        Dim DefaultPort As Integer = If(IsBedrock, 19132, 25565)
        Dim AddressInput = MyMsgBoxInput("服务器地址", $"输入服务器 IP 与端口（省略端口时默认 {DefaultPort}）。", OldAddress,
                                         HintText:=If(IsBedrock, "例如：play.example.com:19132", "例如：mc.example.com:25565"))
        If AddressInput Is Nothing Then Return
        Dim Normalized As String = ""
        Dim Err = ModServerList.ServerCheckAddress(AddressInput, Normalized, DefaultPort)
        If Err IsNot Nothing Then
            Hint(Err, HintType.Red)
            Return
        End If

        Dim VersionInput = MyMsgBoxInput("游戏版本（可选）", "记录推荐或兼容的 Minecraft 版本，方便区分；直接确定可留空。", OldVersion, HintText:="例如：1.20.1")
        If VersionInput Is Nothing Then Return
        Dim DescInput = MyMsgBoxInput("备注（可选）", "填写服务器简介、游戏规则等；直接确定可留空。", OldDesc, HintText:="例如： Survival · 纯净生存")
        If DescInput Is Nothing Then Return

        Dim Store = ModServerList.ServerListLoad(SelectedMcInstance)
        If IsEdit Then
            Dim Target = Store.Servers.FirstOrDefault(Function(s) s.Id = Server.Id)
            If Target Is Nothing Then Target = Server
            Target.Name = Name
            Target.Address = Normalized
            Target.Version = VersionInput.Trim()
            Target.Description = DescInput.Trim()
            Target.Id = ModServerList.ServerId(Name, Normalized)
        Else
            Store.Servers.Add(New ServerEntry With {
                .Id = Guid.NewGuid().ToString("N"),
                .Name = Name,
                .Address = Normalized,
                .Version = VersionInput.Trim(),
                .Description = DescInput.Trim()
            })
        End If
        ModServerList.ServerListSave(Store, SelectedMcInstance)
        DataStore = Store
        AllServers = Store.Servers
        RenderFilteredList()
        Hint(If(IsEdit, "已保存服务器修改", $"已添加服务器「{Name}」"), HintType.Green)
    End Sub

    Private Sub DeleteServer(Server As ServerEntry)
        If Server Is Nothing Then Return
        If MyMsgBox($"确定要删除服务器「{Server.Name}」（{Server.Address}）吗？", "删除服务器", "删除", "取消", IsWarn:=True) <> 1 Then Return
        Dim Store = ModServerList.ServerListLoad(SelectedMcInstance)
        Store.Servers.RemoveAll(Function(s) s.Id = Server.Id)
        If Store.AutoJoinId = Server.Id Then
            Store.AutoJoinId = ""
            Dim Instance = SelectedMcInstance
            If Instance IsNot Nothing AndAlso Not Instance.IsBedrock Then Settings.Set("VersionServerEnter", "", Instance)
        End If
        ModServerList.ServerListSave(Store, SelectedMcInstance)
        LatencyMap.Remove(Server.Id)
        DataStore = Store
        AllServers = Store.Servers
        RenderFilteredList()
        Hint($"已删除服务器「{Server.Name}」", HintType.Green)
    End Sub

    Private Sub BtnAdd_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnAdd.Click, BtnHintAdd.Click
        AddOrEditServer(Nothing)
    End Sub

    Private Sub BtnPlayDefault_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnPlayDefault.Click
        Dim Store = ModServerList.ServerListLoad(SelectedMcInstance)
        Dim Target = Store.Servers.FirstOrDefault(Function(s) s.Id = Store.AutoJoinId)
        If Target Is Nothing Then
            Hint("还没有设置默认服务器，请先给一个服务器点「设为默认」！", HintType.Blue)
            Return
        End If
        LaunchServer(Target)
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        ReloadList()
    End Sub

    Private Sub BtnCheckAll_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnCheckAll.Click
        If AllServers.Count = 0 Then Return
        Dim Snapshot = AllServers.ToList()
        Hint("正在检测服务器连通性……", HintType.Blue)
        RunInNewThread(
            Sub()
                Dim IsBedrock As Boolean = SelectedMcInstance IsNot Nothing AndAlso SelectedMcInstance.IsBedrock
                For Each Server In Snapshot
                    Dim Ms = If(IsBedrock, ModServerList.BedrockServerTryConnect(Server.Address), ModServerList.ServerTryConnect(Server.Address))
                    RunInUi(Sub()
                                LatencyMap(Server.Id) = Ms
                                RenderFilteredList()
                            End Sub)
                Next
                RunInUi(Sub() Hint("服务器连通性检测完成", HintType.Green))
            End Sub, "Server Ping")
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        ReloadList()
    End Sub

End Class
