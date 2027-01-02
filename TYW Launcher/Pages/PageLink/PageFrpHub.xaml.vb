''' <summary>
''' FRP 集合页：联机侧栏只保留一个「FRP」入口，各服务商分类在本页内切换。
''' </summary>
Public Class PageFrpHub
    Inherits MyPageRight
    Implements IRefreshable

    Private CurrentSub As Integer = 0
    Private IsSwitching As Boolean = False

    Private Sub CatCheck(sender As Object, e As RouteEventArgs) Handles ItemFrpCustom.Check,
        ItemFrpChml.Check, ItemFrpOpen.Check, ItemFrpSakura.Check, ItemFrpNatApp.Check
        If IsSwitching OrElse sender Is Nothing OrElse sender.Tag Is Nothing Then Return
        ShowSub(Val(sender.Tag))
    End Sub

    Private Sub HubLoaded() Handles Me.Loaded
        UpdateExtensions()
        If PanFrpContent.Children.Count = 0 Then ShowSub(CurrentSub)
    End Sub

    ''' <summary>切换到某个 FRP 服务商子页面（0 自定义 / 1 CHML / 2 Open / 3 樱花 / 4 NatApp）。</summary>
    Public Sub ShowSub(Id As Integer)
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
                If Not ModFrp.FrpNatAppExtensionLoaded() Then Id = 0 : Target = FrmFrpCustom
                If Id = 4 Then
                    If FrmFrpNatApp Is Nothing Then FrmFrpNatApp = New PageFrpNatApp
                    Target = FrmFrpNatApp
                End If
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
        Finally
            IsSwitching = False
        End Try

        PanFrpContent.Children.Clear()
        PanFrpContent.Children.Add(Target)
    End Sub

    ''' <summary>NatApp 只在闭源拓展加载后出现；卸载后自动退回自定义 FRP。</summary>
    Public Sub UpdateExtensions()
        If ItemFrpNatApp Is Nothing Then Return
        If ModFrp.FrpNatAppExtensionLoaded() Then
            ItemFrpNatApp.Visibility = Visibility.Visible
        Else
            If CurrentSub = 4 Then ShowSub(0)
            ItemFrpNatApp.Visibility = Visibility.Collapsed
        End If
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        UpdateExtensions()
        Select Case CurrentSub
            Case 0 : FrmFrpCustom?.Refresh()
            Case 1 : FrmFrpChml?.Refresh()
            Case 2 : FrmFrpOpen?.Refresh()
            Case 3 : FrmFrpSakura?.Refresh()
            Case 4 : FrmFrpNatApp?.Refresh()
        End Select
    End Sub

End Class
