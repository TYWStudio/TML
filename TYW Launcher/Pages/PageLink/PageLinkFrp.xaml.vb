Imports System
Imports System.Collections.Generic
Imports System.Linq
Imports System.Windows.Threading

Public Class PageLinkFrp
    Implements IRefreshable

    Private Config As FrpSettings = New FrpSettings()
    Private AllTunnels As New List(Of FrpTunnelInfo)()
    Private SelectedTunnel As FrpTunnelInfo = Nothing
    Private IsUiLoading As Boolean = False
    Private ReadOnly StatusTimer As New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(600)}

    Private Sub PageLoaded() Handles Me.Loaded
        Config = FrpLoadSettings()
        IsUiLoading = True
        Try
            LoadSettingsToUi()
            UpdateProviderButtons()
            UpdateStatus()
        Finally
            IsUiLoading = False
        End Try
        AddHandler StatusTimer.Tick, AddressOf StatusTimer_Tick
        StatusTimer.Start()
        If Config.Provider <> FrpProvider.Custom OrElse Not String.IsNullOrWhiteSpace(Config.ServerAddress) Then FetchTunnels(False)
    End Sub

    Private Sub PageUnloaded() Handles Me.Unloaded
        StatusTimer.Stop()
        RemoveHandler StatusTimer.Tick, AddressOf StatusTimer_Tick
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        Config = FrpLoadSettings()
        LoadSettingsToUi()
        UpdateProviderButtons()
        FetchTunnels(True)
    End Sub

    Private Sub LoadSettingsToUi()
        TextToken.Text = If(Config.Token, "")
        TextFrpc.Text = If(Config.FrpcPath, "")
        TextServer.Text = If(Config.ServerAddress, "")
        TextServerPort.Text = If(Config.ServerPort > 0, Config.ServerPort.ToString(), "7000")
        TextUser.Text = If(Config.User, "")
        TextTunnelName.Text = If(Config.TunnelName, "minecraft")
        TextProxyType.Text = If(Config.ProxyType, "tcp")
        TextLocalIp.Text = If(Config.LocalIp, "127.0.0.1")
        TextLocalPort.Text = If(Config.LocalPort > 0, Config.LocalPort.ToString(), "25565")
        TextRemotePort.Text = If(Config.RemotePort > 0, Config.RemotePort.ToString(), "")
        TextChmlNode.Text = If(Config.ChmlNode, "")
    End Sub

    Private Sub SaveUiToSettings()
        Config.Token = TextToken.Text.Trim()
        Config.FrpcPath = TextFrpc.Text.Trim()
        Config.ServerAddress = TextServer.Text.Trim()
        Dim Port As Integer
        Config.ServerPort = If(Integer.TryParse(TextServerPort.Text.Trim(), Port), Port, 7000)
        Config.User = TextUser.Text.Trim()
        Config.TunnelName = TextTunnelName.Text.Trim()
        Config.ProxyType = TextProxyType.Text.Trim()
        Config.LocalIp = TextLocalIp.Text.Trim()
        Config.LocalPort = If(Integer.TryParse(TextLocalPort.Text.Trim(), Port), Port, 25565)
        Config.RemotePort = If(Integer.TryParse(TextRemotePort.Text.Trim(), Port), Port, 0)
        Config.ChmlNode = TextChmlNode.Text.Trim()
        FrpSaveSettings(Config)
    End Sub

    Private Sub UpdateProviderButtons()
        Dim Buttons = New Dictionary(Of FrpProvider, MyButton) From {
            {FrpProvider.Custom, BtnProviderCustom},
            {FrpProvider.ChmlFrp, BtnProviderChml},
            {FrpProvider.OpenFrp, BtnProviderOpen},
            {FrpProvider.SakuraFrp, BtnProviderSakura}
        }
        For Each Pair In Buttons
            Pair.Value.ColorType = If(Pair.Key = Config.Provider, MyButton.ColorState.Highlight, MyButton.ColorState.Normal)
        Next
        Select Case Config.Provider
            Case FrpProvider.ChmlFrp
                LabNote.Text = "CHMLFrp：填入用户令牌后点「获取隧道列表」，选择隧道并指定 CHMLFrp 官网下载的 frpc.exe，启动后即可获得外网连接地址。"
            Case FrpProvider.OpenFrp
                LabNote.Text = "OpenFrp：填入访问密钥后获取隧道列表并使用 OpenFrp 专用 frpc 启动。隧道列表由 OpenFrp OPENAPI 提供；此项目由社区开发，OpenFrp 官方不负责除节点问题以外的技术支持。"
            Case FrpProvider.SakuraFrp
                LabNote.Text = "樱花 Frp（SakuraFrp）：填入管理面板的访问密钥后获取隧道列表，使用 SakuraFrp 专用 frpc 启动，无需手写 frpc.ini。"
            Case Else
                LabNote.Text = "自定义 FRP：填写 frps 地址、端口、认证信息与映射端口，启动器会生成 frpc.ini 并调用你选择的 frpc.exe；也可直接用于任意自建 frp 服务器。"
        End Select
    End Sub

    Private Sub SetProvider(Provider As FrpProvider)
        If IsUiLoading Then Return
        SaveUiToSettings()
        Config.Provider = Provider
        FrpSaveSettings(Config)
        UpdateProviderButtons()
        FetchTunnels(False)
    End Sub

    Private Sub BtnProviderCustom_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnProviderCustom.Click
        SetProvider(FrpProvider.Custom)
    End Sub

    Private Sub BtnProviderChml_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnProviderChml.Click
        SetProvider(FrpProvider.ChmlFrp)
    End Sub

    Private Sub BtnProviderOpen_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnProviderOpen.Click
        SetProvider(FrpProvider.OpenFrp)
    End Sub

    Private Sub BtnProviderSakura_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnProviderSakura.Click
        SetProvider(FrpProvider.SakuraFrp)
    End Sub

    Private Sub BtnBrowseFrpc_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnBrowseFrpc.Click
        Dim Files = Dialogs.SelectFile("选择 frpc.exe", False, filter:={({"exe"}, "frpc 程序 (*.exe)")})
        If Files Is Nothing OrElse Not Files.Any Then Return
        TextFrpc.Text = Files.First()
        SaveUiToSettings()
    End Sub

    Private Sub BtnSave_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSave.Click
        SaveUiToSettings()
        Hint("FRP 配置已保存", Log:=False)
    End Sub

    Private Sub BtnFetch_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnFetch.Click
        SaveUiToSettings()
        FetchTunnels(True)
    End Sub

    ''' <summary>后台拉取隧道列表并渲染。</summary>
    Public Sub FetchTunnels(ShowSuccessHint As Boolean)
        Dim Snapshot = FrpLoadSettings()
        Dim ProviderName = FrpProviderName(Snapshot.Provider)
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
                                        RenderTunnels()
                                        MyMsgBox("获取 " & ProviderName & " 隧道列表失败：" & ex.Message, "FRP 隧道", "确定")
                                    End Sub)
                        End Try
                    End Sub, "FRP Fetch Tunnels")
    End Sub

    Private Sub RenderTunnels()
        PanList.Children.Clear()
        LabCount.Text = If(AllTunnels.Count = 0, "暂无隧道", $"共 {AllTunnels.Count} 条隧道")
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
                  If(Tunnel.RemotePort > 0, $" → {Tunnel.RemoteHost}:{Tunnel.RemotePort}", ""))
        If Tunnel.Online Then Parts.Add("在线")
        Return String.Join("　", Parts)
    End Function

    Private Sub BtnStart_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnStart.Click
        SaveUiToSettings()
        Dim Target = SelectedTunnel
        If Target Is Nothing Then
            MyMsgBox("请先获取并选择一条隧道（或填写自定义服务器信息后点「获取隧道列表」）。", "FRP 隧道", "确定")
            Return
        End If
        If ModFrp.FrpCurrentSession IsNot Nothing AndAlso ModFrp.FrpCurrentSession.IsRunning Then
            MyMsgBox("已有 FRP 隧道正在运行，请先点击「停止隧道」。", "FRP 隧道", "确定")
            Return
        End If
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

    Private Sub BtnStop_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnStop.Click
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

    Private Sub BtnCopy_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnCopy.Click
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

    Private Sub UpdateStatus()
        Dim Session = ModFrp.FrpCurrentSession
        If Session Is Nothing OrElse Not Session.IsRunning Then
            LabStatus.Text = "状态：未启动"
            LabAddress.Text = If(Session IsNot Nothing, "上次启动地址：" & Session.TargetAddress, "选择隧道并点击「启动隧道」后，frpc 日志会显示在这里。")
            LabLog.Text = If(Session IsNot Nothing AndAlso Session.Log <> "", Session.Log, "启动隧道后这里会显示 frpc 的输出日志。")
            Return
        End If
        LabStatus.Text = "状态：运行中（" & FrpProviderName(Session.Provider) & "，已运行 " &
                         CInt((DateTime.Now - Session.StartedAt).TotalMinutes) & " 分钟）"
        LabAddress.Text = If(String.IsNullOrWhiteSpace(Session.TargetAddress), "公网地址请以 frpc 日志为准", "公网连接地址：" & Session.TargetAddress)
        LabLog.Text = Session.Log
    End Sub

End Class
