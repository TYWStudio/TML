Imports Newtonsoft.Json.Linq

''' <summary>VoxLink 联机页面：与陶瓦一致，首次使用自动下载内核；支持建房、加房、大厅与事件流状态。</summary>
Public Class PageLinkVoxLink
    Inherits MyPageRight
    Implements IRefreshable

    Private ReadOnly Session As New VoxLinkSessionState()
    Private Busy As Boolean = False
    Private ReadOnly ModSyncModes As String() = {"gate", "skip", "apply", "off"}
    Private Const LobbyPageSize As Integer = 8
    Private LobbyPage As Integer = 1
    Private LobbyTotal As Integer = 0

    Private Sub PageLoaded() Handles Me.Loaded
        UpdateKernelUi()
        UpdateStateUi()
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        UpdateKernelUi()
        UpdateStateUi()
    End Sub

    Private Sub UpdateKernelUi()
        If LabKernel Is Nothing Then Return
        Dim Cat = ModVoxLink.VoxLoadCatalog()
        If ModVoxLink.VoxLinkIsCliReady() Then
            LabKernel.Text = "内核状态：已就绪（VoxLink " & Cat.Version & "，启动时自动校验 SHA-256）"
            BtnInit.Text = "检查内核更新"
        Else
            LabKernel.Text = "内核状态：未下载（打开页面不下载，首次使用时自动从服务端获取官方 CLI）"
            BtnInit.Text = "立即下载内核"
        End If
    End Sub

    Private Sub SetBusy(Running As Boolean)
        Busy = Running
        BtnInit.IsEnabled = Not Running
        BtnLobby.IsEnabled = Not Running
        BtnUi.IsEnabled = Not Running
        BtnCreate.IsEnabled = Not Running
        BtnJoin.IsEnabled = Not Running
    End Sub

    ''' <summary>确保内核就绪后在后台线程执行操作，避免阻塞界面。</summary>
    Private Sub WithCli(Work As Action)
        If Busy Then Return
        SetBusy(True)
        RunInNewThread(Sub()
                           Try
                               ModVoxLink.VoxEnsureCli()
                               RunInUi(Sub() UpdateKernelUi())
                               Work()
                           Catch ex As Exception
                               Logger.Warn(ex, "VoxLink 操作失败")
                               RunInUi(Sub() MyMsgBox("VoxLink 操作失败：" & ex.Message, "VoxLink 联机", "确定"))
                           Finally
                               RunInUi(Sub() SetBusy(False))
                           End Try
                       End Sub, "VoxLink Task")
    End Sub

    Private Sub UpdateStateUi()
        If LabRoomState Is Nothing Then Return
        If Session.Running Then
            LabRoomState.Text = "状态：运行中（" & If(Session.Status, "已连接") &
                                If(Session.Phase <> "", " · " & Session.Phase, "") & "）"
        ElseIf Not String.IsNullOrWhiteSpace(Session.Detail) Then
            LabRoomState.Text = "状态：" & Session.Detail
        Else
            LabRoomState.Text = "状态：未连接"
        End If
        LabRoomCode.Text = Session.RoomCode
        LabAddress.Text = Session.Address
        LabLog.Text = If(Session.Logs.Count > 0, String.Join(vbCrLf, Session.Logs),
                         "启动房间后这里会显示 VoxLink 的连接过程。")
    End Sub

    Private Sub StartSession(Args As String)
        Try
            ModVoxLink.VoxStartSession(Args, Session, Sub(s) RunInUi(AddressOf UpdateStateUi))
            RunInUi(Sub() UpdateStateUi())
        Catch ex As Exception
            RunInUi(Sub() MyMsgBox("启动 VoxLink 房间失败：" & ex.Message, "VoxLink 联机", "确定"))
        End Try
    End Sub

    Private Sub BtnInit_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnInit.Click
        WithCli(Sub() RunInUi(Sub() Hint("VoxLink 内核已就绪", Log:=False)))
    End Sub

    Private Sub BtnUi_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnUi.Click
        WithCli(Sub() ModVoxLink.VoxLaunchUi())
    End Sub

    Private Sub BtnCreate_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnCreate.Click
        Dim RoomName = TextRoomName.Text.Trim()
        If RoomName = "" Then RoomName = "TYW 的房间"
        Dim Port As Integer = 25565
        If Not Integer.TryParse(TextPort.Text.Trim(), Port) OrElse Port < 1024 OrElse Port > 65535 Then
            MyMsgBox("本地游戏端口需在 1024–65535 之间", "VoxLink 联机", "确定")
            Return
        End If
        Dim Visible = If(CheckPublic.IsChecked.HasValue AndAlso CheckPublic.IsChecked.Value, "true", "false")
        Dim Args = "room create --name " & ModVoxLink.VoxArg(RoomName) & " --port " & Port & " --public=" & Visible
        Dim Pass = If(TextCreatePassword IsNot Nothing, TextCreatePassword.Password, "")
        If Pass <> "" Then Args &= " --password " & ModVoxLink.VoxArg(Pass)
        WithCli(Sub() StartSession(Args))
    End Sub

    Private Sub BtnJoin_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnJoin.Click
        Dim Code = TextCode.Text.Trim().ToUpperInvariant()
        If Code.Length < 6 Then
            MyMsgBox("请输入 6 位房间码或 HL 房间码", "VoxLink 联机", "确定")
            Return
        End If
        JoinRoom(Code)
    End Sub

    ''' <summary>用房间码与可选密码加入房间。</summary>
    Private Sub JoinRoom(Code As String, Optional Password As String = Nothing)
        Dim Pass As String
        If Password Is Nothing Then
            Pass = If(TextJoinPassword IsNot Nothing, TextJoinPassword.Password, "")
        Else
            Pass = Password
        End If
        Dim Idx = ComboModSync.SelectedIndex
        If Idx < 0 OrElse Idx >= ModSyncModes.Length Then Idx = 0
        Dim Args = "room join --code " & Code & " --modsync " & ModSyncModes(Idx)
        If Pass <> "" Then Args &= " --password " & ModVoxLink.VoxArg(Pass)
        WithCli(Sub() StartSession(Args))
    End Sub

    ''' <summary>加载公开大厅指定页。</summary>
    Private Sub LoadLobby(Page As Integer)
        WithCli(Sub()
                    Dim Total As Integer = 0
                    Dim Rooms = ModVoxLink.VoxFetchLobby(Page, LobbyPageSize, Total)
                    RunInUi(Sub() RenderLobby(Rooms, Total, Page))
                End Sub)
    End Sub

    Private Sub BtnLobby_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnLobby.Click
        LoadLobby(LobbyPage)
    End Sub

    Private Sub BtnLobbyPrev_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnLobbyPrev.Click
        If LobbyPage > 1 Then LoadLobby(LobbyPage - 1)
    End Sub

    Private Sub BtnLobbyNext_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnLobbyNext.Click
        Dim MaxPage = Math.Max(1, CInt(Math.Ceiling(LobbyTotal / CDbl(LobbyPageSize))))
        If LobbyPage < MaxPage Then LoadLobby(LobbyPage + 1)
    End Sub

    Private Sub BtnStop_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnStop.Click
        Session.Running = False
        Session.Status = ""
        Session.Phase = ""
        Session.Address = ""
        Session.RoomCode = ""
        Session.Detail = "已手动断开"
        ModVoxLink.VoxStopSession()
        Session.AppendLog("已手动断开 VoxLink 会话")
        UpdateStateUi()
    End Sub

    Private Sub BtnCopyCode_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnCopyCode.Click
        If String.IsNullOrWhiteSpace(Session.RoomCode) Then
            Hint("当前没有房间码", Log:=False)
            Return
        End If
        Try
            Clipboard.SetText(Session.RoomCode)
            Hint("已复制房间码：" & Session.RoomCode, Log:=False)
        Catch ex As Exception
            MyMsgBox("复制失败：" & ex.Message, "VoxLink 联机", "确定")
        End Try
    End Sub

    Private Sub BtnCopyAddress_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnCopyAddress.Click
        If String.IsNullOrWhiteSpace(Session.Address) Then
            Hint("当前没有可用的连接地址", Log:=False)
            Return
        End If
        Try
            Clipboard.SetText(Session.Address)
            Hint("已复制地址：" & Session.Address, Log:=False)
        Catch ex As Exception
            MyMsgBox("复制失败：" & ex.Message, "VoxLink 联机", "确定")
        End Try
    End Sub

    Private Sub RenderLobby(Rooms As List(Of JObject), Total As Integer, Page As Integer)
        LobbyTotal = Total
        Dim MaxPage As Integer = Math.Max(1, CInt(Math.Ceiling(Total / CDbl(LobbyPageSize))))
        If Page > MaxPage Then
            LobbyPage = MaxPage
            LoadLobby(MaxPage)
            Return
        End If
        LobbyPage = Page
        PanLobby.Children.Clear()
        If PanLobbyPager IsNot Nothing Then
            PanLobbyPager.Visibility = If(Total <= LobbyPageSize, Visibility.Collapsed, Visibility.Visible)
            LabLobbyPage.Text = "第 " & LobbyPage & " / " & MaxPage & " 页，共 " & Total & " 个房间"
            BtnLobbyPrev.IsEnabled = LobbyPage > 1
            BtnLobbyNext.IsEnabled = LobbyPage < MaxPage
        End If
        If Rooms Is Nothing OrElse Rooms.Count = 0 Then
            PanLobby.Children.Add(New TextBlock With {.Text = "暂无公开房间。", .FontSize = 12, .Opacity = 0.7})
            Return
        End If
        For Each Room In Rooms
            Dim Code = JStr(Room, "code")
            Dim Title = JStr(Room, "name")
            If Title = "" Then Title = "未命名房间"
            Dim Players = JStr(Room, "currentPlayers", "playerCount", "players", "online")
            Dim MaxPlayers = JStr(Room, "maxPlayers")
            If Players <> "" AndAlso MaxPlayers <> "" Then Players &= " / " & MaxPlayers
            Dim HasPwd As Boolean = False
            If Room("hasPassword") IsNot Nothing Then Boolean.TryParse(Room("hasPassword").ToString(), HasPwd)
            Dim Extra As String = If(Players <> "", "　" & Players & " 人", "") &
                                  If(JStr(Room, "region") <> "", "　" & JStr(Room, "region"), "") &
                                  If(HasPwd, "　[需密码]", "")
            Dim Row As New Grid With {.Margin = New Thickness(0, 0, 0, 8)}
            Row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            Row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(90)})
            Dim Info As New TextBlock With {
                .Text = Title & "  ·  " & Code & vbCrLf &
                        "版本 " & If(JStr(Room, "gameVersion"), "未知") & "  ·  " &
                        If(JStr(Room, "source"), "voxlink") & Extra,
                .FontSize = 12, .TextWrapping = TextWrapping.Wrap, .VerticalAlignment = VerticalAlignment.Center}
            Grid.SetColumn(Info, 0)
            Dim Btn As New MyButton With {.Text = "加入", .MinWidth = 80, .Padding = New Thickness(10, 0, 10, 0),
                                          .Tag = Room, .HorizontalAlignment = HorizontalAlignment.Right}
            AddHandler Btn.Click, AddressOf LobbyJoin_Click
            Grid.SetColumn(Btn, 1)
            Row.Children.Add(Info)
            Row.Children.Add(Btn)
            PanLobby.Children.Add(Row)
        Next
    End Sub

    Private Sub LobbyJoin_Click(sender As Object, e As MouseButtonEventArgs)
        Dim Room = TryCast(If(TypeOf sender Is FrameworkElement, DirectCast(sender, FrameworkElement).Tag, Nothing), JObject)
        If Room Is Nothing Then Return
        Dim Code = JStr(Room, "code")
        If String.IsNullOrWhiteSpace(Code) Then Return
        Dim HasPwd As Boolean = False
        If Room("hasPassword") IsNot Nothing Then Boolean.TryParse(Room("hasPassword").ToString(), HasPwd)
        TextCode.Text = Code
        Dim EnteredPass As String = ""
        If TextJoinPassword IsNot Nothing Then EnteredPass = TextJoinPassword.Password
        If HasPwd AndAlso EnteredPass = "" Then
            TextJoinPassword.Focus()
            Hint("该房间设有密码，请先在「加入房间 → 房间密码」填写密码，再点击「加入房间」。", HintType.Blue, True)
            Return
        End If
        JoinRoom(Code)
    End Sub

End Class
