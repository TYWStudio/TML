''' <summary>
''' FRP 集合页：联机侧栏只保留一个「FRP」入口，各服务商分类在本页内切换。
''' </summary>
Public Class PageFrpHub
    Inherits MyPageRight
    Implements IRefreshable

    Private CurrentSub As Integer = 0
    Private IsSwitching As Boolean = False

    Private Sub CatCheck(sender As Object, e As RouteEventArgs) Handles ItemFrpCustom.Check,
        ItemFrpChml.Check, ItemFrpOpen.Check, ItemFrpSakura.Check, ItemFrpNatApp.Check, ItemFrpMeFrp.Check
        If IsSwitching OrElse sender Is Nothing OrElse sender.Tag Is Nothing Then Return
        ShowSub(Val(sender.Tag))
    End Sub

    Private Sub HubLoaded() Handles Me.Loaded
        UpdateExtensions()
        If PanFrpContent.Children.Count = 0 Then ShowSub(CurrentSub)
    End Sub

    ''' <summary>切换到某个 FRP 服务商子页面（0 自定义 / 1 CHML / 2 Open / 3 樱花 / 4 NatApp / 5 ME Frp）。</summary>
    Public Sub ShowSub(Id As Integer)
        If Id = 4 AndAlso Not ModFrp.FrpNatAppExtensionLoaded() Then Id = 0
        Dim Target As MyPageRight = Nothing
        Select Case Id
            Case 0
                If FrmFrpCustom Is Nothing Then FrmFrpCustom = New PageFrpCustom
                Target = FrmFrpCustom
            Case 1
                If FrmFrpChml Is Nothing Then FrmFrpChml = New PageFrpChml
                Target = FrmFrpChml
            Case 2
                If FrmFrpOpen Is Nothing Then FrmFrpOpen = New PageFrpOpen
                Target = FrmFrpOpen
            Case 3
                If FrmFrpSakura Is Nothing Then FrmFrpSakura = New PageFrpSakura
                Target = FrmFrpSakura
            Case 4
                If FrmFrpNatApp Is Nothing Then FrmFrpNatApp = New PageFrpNatApp
                Target = FrmFrpNatApp
            Case 5
                If FrmFrpMeFrp Is Nothing Then FrmFrpMeFrp = New PageFrpMeFrp
                Target = FrmFrpMeFrp
            Case Else
                Id = 0
                If FrmFrpCustom Is Nothing Then FrmFrpCustom = New PageFrpCustom
                Target = FrmFrpCustom
        End Select
        If Target Is Nothing Then Return

        IsSwitching = True
        Try
            CurrentSub = Id
            ItemFrpCustom.Checked = (Id = 0)
            ItemFrpChml.Checked = (Id = 1)
            ItemFrpOpen.Checked = (Id = 2)
            ItemFrpSakura.Checked = (Id = 3)
            ItemFrpNatApp.Checked = (Id = 4)
            ItemFrpMeFrp.Checked = (Id = 5)
        Finally
            IsSwitching = False
        End Try

        PanFrpContent.Children.Clear()
        PanFrpContent.Children.Add(Target)
    End Sub

    ''' <summary>NatApp 只在闭源拓展已加载后显示，未安装时 FRP 分类里完全不出现。</summary>
    Public Sub UpdateExtensions()
        If ItemFrpNatApp Is Nothing Then Return
        Dim Loaded As Boolean = ModFrp.FrpNatAppExtensionLoaded()
        ItemFrpNatApp.Visibility = If(Loaded, Visibility.Visible, Visibility.Collapsed)
        If Not Loaded AndAlso CurrentSub = 4 Then ShowSub(0)
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        UpdateExtensions()
        Select Case CurrentSub
            Case 0 : FrmFrpCustom?.Refresh()
            Case 1 : FrmFrpChml?.Refresh()
            Case 2 : FrmFrpOpen?.Refresh()
            Case 3 : FrmFrpSakura?.Refresh()
            Case 4 : FrmFrpNatApp?.Refresh()
            Case 5 : FrmFrpMeFrp?.Refresh()
        End Select
    End Sub

End Class
