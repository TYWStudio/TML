Imports System.Windows.Threading

''' <summary>
''' 各 FRP 服务商独立子页面的公共基类：配置持久化、隧道列表、创建/删除、启动/停止、日志。
''' 每个服务商页面自己负责差异化的连接配置 UI 与视觉风格。
''' </summary>
Public MustInherit Class PageFrpBase
    Inherits MyPageRight
    Implements IRefreshable

    Protected Config As FrpSettings = New FrpSettings()
    Protected AllTunnels As New List(Of FrpTunnelInfo)()
    Protected SelectedTunnel As FrpTunnelInfo = Nothing
    Protected IsUiLoading As Boolean = False
    Protected ReadOnly StatusTimer As New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(600)}

    Protected PanList As StackPanel
    Protected LabCount As TextBlock
    Protected LabStatus As TextBlock
    Protected LabAddress As TextBlock
    Protected LabLog As TextBlock
    Protected BtnFetch As MyButton
    Protected BtnCreateTunnel As MyButton
    Protected BtnDeleteTunnel As MyButton
    Protected BtnStart As MyButton
    Protected BtnStop As MyButton
    Protected BtnCopy As MyButton
    Protected ComboNode As ComboBox
    Protected TextNewName As MyTextBox
    Protected TextNewLocalIp As MyTextBox
    Protected TextNewLocalPort As MyTextBox
    Protected TextNewRemotePort As MyTextBox
    Protected TextNewDomain As MyTextBox
    Protected ComboNewType As ComboBox
    Protected LabNodeHint As TextBlock

    Protected MustOverride ReadOnly Property CurrentProvider As FrpProvider

    ''' <summary>子类覆盖：显示哪些创建隧道的字段。</summary>
    Protected Overridable ReadOnly Property ShowNodeField As Boolean
        Get
            Return True
        End Get
    End Property
    Protected Overridable ReadOnly Property ShowRemotePortField As Boolean
        Get
            Return True
        End Get
    End Property
    Protected Overridable ReadOnly Property ShowDomainField As Boolean
        Get
            Return False
        End Get
    End Property
    Protected Overridable ReadOnly Property ShowCreateSection As Boolean
        Get
            Return True
        End Get
    End Property
    Protected Overridable ReadOnly Property CreateSectionTitle As String
        Get
            Return "创建隧道"
        End Get
    End Property

    ''' <summary>子类覆盖：把服务商专属 UI 同步到 Config / 从 Config 加载到 UI。</summary>
    Protected Overridable Sub LoadProviderUi()
    End Sub

    Protected Overridable Sub SaveProviderUi()
    End Sub

    ''' <summary>子类覆盖：拉取服务商节点列表用于创建隧道时选择。</summary>
    Protected Overridable Function FetchNodes() As List(Of JObject)
        Return New List(Of JObject)()
    End Function

    Protected Sub PageLoadedBase() Handles Me.Loaded
        Config = FrpLoadSettings(CurrentProvider)
        Config.Provider = CurrentProvider
        IsUiLoading = True
        Try
            LoadProviderUi()
        Finally
            IsUiLoading = False
        End Try
        AddHandler StatusTimer.Tick, AddressOf StatusTimer_Tick
        StatusTimer.Start()
        UpdateStatus()
        If CanFetchOnLoad() Then FetchTunnels(False, False)
    End Sub

    Protected Sub PageUnloadedBase() Handles Me.Unloaded
        StatusTimer.Stop()
        RemoveHandler StatusTimer.Tick, AddressOf StatusTimer_Tick
    End Sub

    ''' <summary>默认不在进入页面时自动请求服务商 API，避免旧令牌或空令牌触发报错弹窗。</summary>
    Protected Overridable Function CanFetchOnLoad() As Boolean
        Return CurrentProvider = FrpProvider.Custom
    End Function

    ''' <summary>是否需要访问密钥才能调用服务商 API（自定义 / NatApp 支持本地隧道）。</summary>
    Protected Overridable ReadOnly Property RequiresTokenForApi As Boolean
        Get
            Return CurrentProvider <> FrpProvider.Custom AndAlso CurrentProvider <> FrpProvider.NatApp
        End Get
    End Property

    Public Sub Refresh() Implements IRefreshable.Refresh
        Config = FrpLoadSettings(CurrentProvider)
        Config.Provider = CurrentProvider
        IsUiLoading = True
        Try
            LoadProviderUi()
        Finally
            IsUiLoading = False
        End Try
        FetchTunnels(False, False)
    End Sub

    ''' <summary>子类在 XAML 中放一个 Name="PanCommon" 的 StackPanel，由基类填充公共区块。</summary>
    Protected Sub InitCommon(PanCommon As StackPanel)
        If PanCommon Is Nothing Then Return
        PanCommon.Children.Clear()

        If ShowCreateSection Then
            Dim CreateCard As New MyCard With {.Title = CreateSectionTitle, .Margin = New Thickness(0, 0, 0, 15)}
            Dim CreatePanel As New StackPanel With {.Margin = New Thickness(20, 44, 18, 18)}
            CreateCard.Children.Add(CreatePanel)

            Dim Row1 As New Grid With {.Margin = New Thickness(0, 0, 0, 10), .Height = 28}
            Row1.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(90)})
            Row1.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            Row1.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(90)})
            Row1.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(80)})
            Row1.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(95)})
            Dim L1 As New TextBlock With {.Text = "隧道名称", .VerticalAlignment = VerticalAlignment.Center}
            TextNewName = New MyTextBox With {.Height = 28, .HintText = "例如 TYW-Minecraft", .Margin = New Thickness(0, 0, 10, 0)}
            Dim L2 As New TextBlock With {.Text = "协议", .VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(0, 0, 10, 0)}
            ComboNewType = New ComboBox With {.Height = 28, .VerticalAlignment = VerticalAlignment.Center, .SelectedIndex = 0}
            ComboNewType.Items.Add("tcp")
            ComboNewType.Items.Add("udp")
            ComboNewType.Items.Add("http")
            ComboNewType.Items.Add("https")
            Grid.SetColumn(L1, 0) : Grid.SetColumn(TextNewName, 1) : Grid.SetColumn(L2, 2) : Grid.SetColumn(ComboNewType, 3)
            Row1.Children.Add(L1) : Row1.Children.Add(TextNewName) : Row1.Children.Add(L2) : Row1.Children.Add(ComboNewType)
            CreatePanel.Children.Add(Row1)

            Dim Row2 As New Grid With {.Margin = New Thickness(0, 0, 0, 10), .Height = 28}
            Row2.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(90)})
            Row2.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            Row2.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(90)})
            Row2.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(80)})
            Row2.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(95)})
            Dim L3 As New TextBlock With {.Text = "本地映射", .VerticalAlignment = VerticalAlignment.Center}
            TextNewLocalIp = New MyTextBox With {.Height = 28, .Text = "127.0.0.1", .Margin = New Thickness(0, 0, 10, 0)}
            Dim L4 As New TextBlock With {.Text = "本地端口", .VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(0, 0, 10, 0)}
            TextNewLocalPort = New MyTextBox With {.Height = 28, .Text = "25565"}
            Grid.SetColumn(L3, 0) : Grid.SetColumn(TextNewLocalIp, 1) : Grid.SetColumn(L4, 2) : Grid.SetColumn(TextNewLocalPort, 3)
            Row2.Children.Add(L3) : Row2.Children.Add(TextNewLocalIp) : Row2.Children.Add(L4) : Row2.Children.Add(TextNewLocalPort)
            CreatePanel.Children.Add(Row2)

            Dim Row3 As New Grid With {.Margin = New Thickness(0, 0, 0, 10), .Height = 28}
            Row3.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(90)})
            Row3.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            Row3.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(90)})
            Row3.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            Dim L5 As New TextBlock With {.Text = If(ShowNodeField, "节点", "远端地址"), .VerticalAlignment = VerticalAlignment.Center}
            ComboNode = New ComboBox With {.Height = 28, .IsEditable = True, .Margin = New Thickness(0, 0, 10, 0)}
            TextNewRemotePort = New MyTextBox With {.Height = 28, .HintText = If(ShowRemotePortField, "远程端口", "可留空")}
            TextNewDomain = New MyTextBox With {.Height = 28, .HintText = "绑定域名（HTTP/HTTPS）"}
            Grid.SetColumn(L5, 0) : Grid.SetColumn(ComboNode, 1) : Grid.SetColumn(TextNewRemotePort, 3)
            Row3.Children.Add(L5) : Row3.Children.Add(ComboNode)
            If ShowRemotePortField Then
                Dim L6 As New TextBlock With {.Text = "远程端口", .VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(0, 0, 10, 0)}
                Grid.SetColumn(L6, 2)
                Row3.Children.Add(L6)
                Row3.Children.Add(TextNewRemotePort)
            End If
            CreatePanel.Children.Add(Row3)
            If ShowDomainField Then
                Dim Row4 As New Grid With {.Margin = New Thickness(0, 0, 0, 10), .Height = 28}
                Row4.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(90)})
                Row4.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
                Dim L7 As New TextBlock With {.Text = "绑定域名", .VerticalAlignment = VerticalAlignment.Center}
                Grid.SetColumn(L7, 0) : Grid.SetColumn(TextNewDomain, 1)
                Row4.Children.Add(L7) : Row4.Children.Add(TextNewDomain)
                CreatePanel.Children.Add(Row4)
            End If

            LabNodeHint = New TextBlock With {.Text = "", .FontSize = 12, .Opacity = 0.65, .TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 0, 0, 10)}
            CreatePanel.Children.Add(LabNodeHint)

            BtnCreateTunnel = New MyButton With {.Text = "创建隧道", .MinWidth = 115, .Padding = New Thickness(13, 0, 13, 0), .HorizontalAlignment = HorizontalAlignment.Left, .ColorType = MyButton.ColorState.Highlight}
            AddHandler BtnCreateTunnel.Click, AddressOf BtnCreateTunnel_Click
            CreatePanel.Children.Add(BtnCreateTunnel)
            PanCommon.Children.Add(CreateCard)
        End If

        Dim ListCard As New MyCard With {.Title = "隧道列表（服务商 API）", .Margin = New Thickness(0, 0, 0, 15)}
        Dim ListPanel As New StackPanel With {.Margin = New Thickness(20, 44, 18, 18)}
        ListCard.Children.Add(ListPanel)
        Dim Actions As New Grid With {.Margin = New Thickness(0, 0, 0, 12), .Height = 32}
        Actions.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Auto)})
        Actions.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Auto)})
        Actions.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Auto)})
        Actions.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Auto)})
        Actions.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Auto)})
        Actions.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        BtnFetch = New MyButton With {.Text = "获取隧道", .MinWidth = 105, .Padding = New Thickness(13, 0, 13, 0), .Margin = New Thickness(0, 0, 12, 0), .ColorType = MyButton.ColorState.Highlight}
        BtnStart = New MyButton With {.Text = "启动", .MinWidth = 76, .Padding = New Thickness(13, 0, 13, 0), .Margin = New Thickness(0, 0, 12, 0)}
        BtnStop = New MyButton With {.Text = "停止", .MinWidth = 76, .Padding = New Thickness(13, 0, 13, 0), .Margin = New Thickness(0, 0, 12, 0)}
        BtnCopy = New MyButton With {.Text = "复制地址", .MinWidth = 92, .Padding = New Thickness(13, 0, 13, 0), .Margin = New Thickness(0, 0, 12, 0)}
        BtnDeleteTunnel = New MyButton With {.Text = "删除隧道", .MinWidth = 92, .Padding = New Thickness(13, 0, 13, 0), .Margin = New Thickness(0, 0, 12, 0), .ColorType = MyButton.ColorState.Red}
        LabCount = New TextBlock With {.VerticalAlignment = VerticalAlignment.Center, .HorizontalAlignment = HorizontalAlignment.Right, .Opacity = 0.6, .FontSize = 12}
        Grid.SetColumn(BtnFetch, 0) : Grid.SetColumn(BtnStart, 1) : Grid.SetColumn(BtnStop, 2)
        Grid.SetColumn(BtnCopy, 3) : Grid.SetColumn(BtnDeleteTunnel, 4) : Grid.SetColumn(LabCount, 5)
        Actions.Children.Add(BtnFetch) : Actions.Children.Add(BtnStart) : Actions.Children.Add(BtnStop)
        Actions.Children.Add(BtnCopy) : Actions.Children.Add(BtnDeleteTunnel) : Actions.Children.Add(LabCount)
        ListPanel.Children.Add(Actions)
        PanList = New StackPanel()
        ListPanel.Children.Add(PanList)
        PanCommon.Children.Add(ListCard)
        AddHandler BtnFetch.Click, AddressOf BtnFetch_Click
        AddHandler BtnStart.Click, AddressOf BtnStart_Click
        AddHandler BtnStop.Click, AddressOf BtnStop_Click
        AddHandler BtnCopy.Click, AddressOf BtnCopy_Click
        AddHandler BtnDeleteTunnel.Click, AddressOf BtnDeleteTunnel_Click

        Dim LogCard As New MyCard With {.Title = "运行状态与 frpc 日志", .Margin = New Thickness(0, 0, 0, 15)}
        Dim LogPanel As New StackPanel With {.Margin = New Thickness(20, 44, 18, 18)}
        LabStatus = New TextBlock With {.Text = "状态：未启动", .FontSize = 14, .Margin = New Thickness(0, 0, 0, 8)}
        LabAddress = New TextBlock With {.Text = "", .TextWrapping = TextWrapping.Wrap, .FontSize = 12, .Opacity = 0.75, .Margin = New Thickness(0, 0, 0, 10)}
        LabLog = New TextBlock With {.Text = "启动隧道后这里会显示客户端输出日志。", .TextWrapping = TextWrapping.Wrap, .FontSize = 12, .Opacity = 0.7}
        Dim LogScroll As New MyScrollViewer With {.Height = 200, .VerticalScrollBarVisibility = ScrollBarVisibility.Auto, .HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled}
        LogScroll.Content = LabLog
        LogPanel.Children.Add(LabStatus) : LogPanel.Children.Add(LabAddress) : LogPanel.Children.Add(LogScroll)
        LogCard.Children.Add(LogPanel)
        PanCommon.Children.Add(LogCard)

        RenderTunnels()
        UpdateStatus()
    End Sub

    Protected Sub SaveConfig()
        Config.Provider = CurrentProvider
        SaveProviderUi()
        FrpSaveSettings(Config)
    End Sub

    Protected Sub BtnFetch_Click(sender As Object, e As MouseButtonEventArgs)
        SaveConfig()
        FetchTunnels(True, True)
    End Sub

    Public Sub FetchTunnels(ShowSuccessHint As Boolean, ShowFailureBox As Boolean)
        Dim Snapshot = FrpLoadSettings(CurrentProvider)
        Snapshot.Provider = CurrentProvider
        Dim ProviderName = FrpProviderName(Snapshot.Provider)
        If RequiresTokenForApi AndAlso String.IsNullOrWhiteSpace(Snapshot.Token) Then
            AllTunnels.Clear()
            SelectedTunnel = Nothing
            RenderTunnels("请先填写并保存 " & ProviderName & " 访问令牌，再获取隧道")
            If ShowSuccessHint Then Hint("请先填写并保存 " & ProviderName & " 访问令牌", Log:=False)
            Return
        End If
        RunInNewThread(Sub()
                        Try
                            Dim Tunnels = ModFrp.FrpFetchTunnels(Snapshot)
                            RunInUi(Sub()
                                        AllTunnels = Tunnels
                                        If SelectedTunnel IsNot Nothing Then
                                            SelectedTunnel = Tunnels.FirstOrDefault(Function(t) t.Id = SelectedTunnel.Id)
                                        End If
                                        If SelectedTunnel Is Nothing AndAlso Tunnels.Any Then SelectedTunnel = Tunnels(0)
                                        RenderTunnels()
                                        UpdateStatus()
                                        If ShowSuccessHint Then Hint($"已获取 {Tunnels.Count} 条 {ProviderName} 隧道", Log:=False)
                                    End Sub)
                        Catch ex As Exception
                            Logger.Warn(ex, "获取 FRP 隧道列表失败")
                            RunInUi(Sub()
                                        AllTunnels.Clear()
                                        SelectedTunnel = Nothing
                                        RenderTunnels("获取失败，请检查令牌与网络")
                                        If ShowFailureBox Then MyMsgBox("获取 " & ProviderName & " 隧道列表失败：" & ex.Message, "FRP 隧道", "确定")
                                    End Sub)
                        End Try
                    End Sub, "FRP Fetch " & ProviderName)
        If ShowNodeField AndAlso (Not RequiresTokenForApi OrElse Not String.IsNullOrWhiteSpace(Snapshot.Token)) Then
            RunInNewThread(Sub()
                            Try
                                Dim Nodes = FetchNodes()
                                RunInUi(Sub()
                                            If ComboNode Is Nothing Then Return
                                            Dim Current = ComboNode.Text
                                            ComboNode.Items.Clear()
                                            For Each N In Nodes
                                                ComboNode.Items.Add(If(JStr(N, "name", "nickname"), JStr(N, "id")))
                                            Next
                                            If Not String.IsNullOrWhiteSpace(Current) Then ComboNode.Text = Current
                                            If LabNodeHint IsNot Nothing Then LabNodeHint.Text = If(Nodes.Count > 0, $"已从服务商 API 获取 {Nodes.Count} 个可选节点，可直接选择或手动填写。", "填写节点名称（可从服务商官网查看）即可创建隧道。")
                                        End Sub)
                            Catch ex As Exception
                                Logger.Warn(ex, "获取 FRP 节点列表失败")
                            End Try
                        End Sub, "FRP Nodes")
        End If
    End Sub

    Protected Sub RenderTunnels(Optional EmptyHint As String = "")
        If PanList Is Nothing Then Return
        PanList.Children.Clear()
        LabCount.Text = If(AllTunnels.Count = 0, If(String.IsNullOrWhiteSpace(EmptyHint), "暂无隧道", EmptyHint), $"共 {AllTunnels.Count} 条隧道")
        For Each Tunnel In AllTunnels
            If Not Tunnel.Enabled Then Continue For
            Dim Item As New MyListItem With {
                .Title = Tunnel.DisplayName,
                .Info = BuildTunnelInfo(Tunnel),
                .Type = MyListItem.CheckType.Clickable,
                .Tag = Tunnel,
                .Height = 46,
                .IsScaleAnimationEnabled = False
            }
            AddHandler Item.Click, Sub(sender As Object, e As MouseEventArgs)
                                       SelectedTunnel = CType(CType(sender, MyListItem).Tag, FrpTunnelInfo)
                                       RenderTunnels()
                                       UpdateStatus()
                                   End Sub
            PanList.Children.Add(Item)
        Next
    End Sub

    Private Function BuildTunnelInfo(Tunnel As FrpTunnelInfo) As String
        Dim Parts As New List(Of String)()
        If Not String.IsNullOrWhiteSpace(Tunnel.Node) Then Parts.Add("节点：" & Tunnel.Node)
        Parts.Add($"{Tunnel.ProxyType.ToUpperInvariant()} {Tunnel.LocalIp}:{Tunnel.LocalPort}" &
                  If(Not String.IsNullOrWhiteSpace(Tunnel.Address), $" → {Tunnel.Address}", ""))
        If Tunnel.Online Then Parts.Add("在线")
        Return String.Join("　", Parts)
    End Function

    Private Sub BtnCreateTunnel_Click(sender As Object, e As MouseButtonEventArgs)
        SaveConfig()
        Dim Draft As New FrpTunnelDraft With {
            .Name = TextNewName.Text.Trim(),
            .Node = If(ComboNode IsNot Nothing, ComboNode.Text.Trim(), ""),
            .ProxyType = If(ComboNewType IsNot Nothing AndAlso ComboNewType.SelectedItem IsNot Nothing, ComboNewType.SelectedItem.ToString(), "tcp"),
            .LocalIp = TextNewLocalIp.Text.Trim(),
            .LocalPort = Val(TextNewLocalPort.Text.Trim()),
            .RemotePort = If(ShowRemotePortField, Val(TextNewRemotePort.Text.Trim()), 0),
            .Domain = If(TextNewDomain IsNot Nothing, TextNewDomain.Text.Trim(), "")}
        If Draft.Name = "" Then Draft.Name = If(CurrentProvider = FrpProvider.NatApp, "NatApp 隧道", "TYW-Minecraft")
        If Draft.LocalPort <= 0 Then Draft.LocalPort = 25565
        If CurrentProvider = FrpProvider.NatApp Then Draft.RemoteHost = If(Config.Token, "").Trim()
        'OpenFrp / SakuraFrp 节点下拉显示名称，这里尝试匹配 API 节点 ID
        If Not String.IsNullOrWhiteSpace(Draft.Node) AndAlso ComboNode IsNot Nothing Then
            Dim Idx = ComboNode.SelectedIndex
            If Idx >= 0 Then
                Try
                    Dim Nodes = FetchNodes()
                    If Idx < Nodes.Count Then Draft.NodeId = JStr(Nodes(Idx), "id", "nid")
                Catch
                End Try
            End If
            If Draft.NodeId = "" Then Draft.NodeId = Draft.Node
        End If
        RunInNewThread(Sub()
                        Try
                            Dim Msg = ModFrp.FrpCreateTunnel(Config, Draft)
                            RunInUi(Sub()
                                        Hint(Msg, Log:=False)
                                        FetchTunnels(True, False)
                                    End Sub)
                        Catch ex As Exception
                            Logger.Warn(ex, "创建 FRP 隧道失败")
                            RunInUi(Sub() MyMsgBox(ex.Message, "创建隧道失败", "确定"))
                        End Try
                    End Sub, "FRP Create")
    End Sub

    Private Sub BtnDeleteTunnel_Click(sender As Object, e As MouseButtonEventArgs)
        SaveConfig()
        Dim Target = SelectedTunnel
        If Target Is Nothing Then
            MyMsgBox("请先获取并选择一条隧道。", "FRP 隧道", "确定")
            Return
        End If
        If MyMsgBox($"确定删除隧道「{Target.DisplayName}」吗？此操作会直接修改服务商账户中的隧道。", "删除 FRP 隧道", "删除", "取消") <> 1 Then Return
        RunInNewThread(Sub()
                        Try
                            Dim Msg = ModFrp.FrpDeleteTunnel(Config, Target)
                            RunInUi(Sub()
                                        Hint(Msg, Log:=False)
                                        FetchTunnels(True, False)
                                    End Sub)
                        Catch ex As Exception
                            Logger.Warn(ex, "删除 FRP 隧道失败")
                            RunInUi(Sub() MyMsgBox(ex.Message, "删除隧道失败", "确定"))
                        End Try
                    End Sub, "FRP Delete")
    End Sub

    Protected Sub BtnStart_Click(sender As Object, e As MouseButtonEventArgs)
        SaveConfig()
        Dim Target = SelectedTunnel
        If Target Is Nothing Then
            MyMsgBox("请先获取并选择一条隧道。", "FRP 隧道", "确定")
            Return
        End If
        If ModFrp.FrpCurrentSession IsNot Nothing AndAlso ModFrp.FrpCurrentSession.IsRunning Then
            MyMsgBox("已有 FRP 隧道正在运行，请先点击「停止」。", "FRP 隧道", "确定")
            Return
        End If
        Hint($"正在准备 {FrpProviderName(CurrentProvider)} 客户端（首次使用会自动下载）……", Log:=False)
        RunInNewThread(Sub()
                        Try
                            ModFrp.FrpStart(Config, Target)
                            RunInUi(Sub()
                                        UpdateStatus()
                                        Hint("FRP 隧道已启动：" & Target.DisplayName, Log:=False)
                                    End Sub)
                        Catch ex As Exception
                            Logger.Warn(ex, "启动 FRP 隧道失败")
                            RunInUi(Sub() MyMsgBox(ex.Message, "启动 FRP 失败", "确定"))
                        End Try
                    End Sub, "FRP Start")
    End Sub

    Protected Sub BtnStop_Click(sender As Object, e As MouseButtonEventArgs)
        Dim Session = ModFrp.FrpCurrentSession
        If Session Is Nothing Then Return
        RunInNewThread(Sub()
                            ModFrp.FrpStop(Session)
                            RunInUi(Sub()
                                        UpdateStatus()
                                        Hint("FRP 隧道已停止", Log:=False)
                                    End Sub)
                        End Sub, "FRP Stop")
    End Sub

    Protected Sub BtnCopy_Click(sender As Object, e As MouseButtonEventArgs)
        Dim Addr = If(ModFrp.FrpCurrentSession IsNot Nothing AndAlso ModFrp.FrpCurrentSession.IsRunning,
                      ModFrp.FrpCurrentSession.TargetAddress,
                      If(SelectedTunnel IsNot Nothing, SelectedTunnel.Address, ""))
        If String.IsNullOrWhiteSpace(Addr) Then
            Hint("当前没有可复制的公网地址", Log:=False)
            Return
        End If
        Try
            Clipboard.SetText(Addr)
            Hint("已复制：" & Addr, Log:=False)
        Catch ex As Exception
            MyMsgBox("复制失败：" & ex.Message, "FRP 隧道", "确定")
        End Try
    End Sub

    Private Sub StatusTimer_Tick(sender As Object, e As EventArgs)
        UpdateStatus()
    End Sub

    Protected Sub UpdateStatus()
        If LabStatus Is Nothing Then Return
        Dim Session = ModFrp.FrpCurrentSession
        If Session Is Nothing OrElse Not Session.IsRunning Then
            LabStatus.Text = "状态：未启动"
            LabAddress.Text = If(Session IsNot Nothing AndAlso Session.Provider = CurrentProvider, "上次启动地址：" & Session.TargetAddress, "选择隧道并点击「启动」后，客户端日志会显示在这里。")
            LabLog.Text = If(Session IsNot Nothing AndAlso Session.Provider = CurrentProvider AndAlso Session.Log <> "", Session.Log, "启动隧道后这里会显示客户端输出日志。")
            Return
        End If
        LabStatus.Text = "状态：运行中（" & FrpProviderName(Session.Provider) & "，已运行 " &
                         CInt((DateTime.Now - Session.StartedAt).TotalMinutes) & " 分钟）"
        LabAddress.Text = If(String.IsNullOrWhiteSpace(Session.TargetAddress), "公网地址请以日志为准", "公网连接地址：" & Session.TargetAddress)
        LabLog.Text = Session.Log
    End Sub

End Class
