Public Class PageFrpNatApp
    Inherits PageFrpBase

    Protected Overrides ReadOnly Property CurrentProvider As FrpProvider
        Get
            Return FrpProvider.NatApp
        End Get
    End Property
    Protected Overrides ReadOnly Property ShowNodeField As Boolean
        Get
            Return False
        End Get
    End Property
    Protected Overrides ReadOnly Property ShowRemotePortField As Boolean
        Get
            Return False
        End Get
    End Property
    Protected Overrides ReadOnly Property CreateSectionTitle As String
        Get
            Return "添加本地 NatApp 隧道（authtoken）"
        End Get
    End Property

    Protected Overrides Sub LoadProviderUi()
        TextToken.Text = If(Config.Token, "")
        TextNatName.Text = If(Config.NatAppName, "")
        If LabNodeHint IsNot Nothing Then LabNodeHint.Text = "创建隧道会使用上方填写的隧道 authtoken；本地端口请在 natapp.cn 隧道配置中设置。"
        UpdateExtStatus()
    End Sub

    Protected Overrides Sub SaveProviderUi()
        Config.Token = TextToken.Text.Trim()
        Config.NatAppName = TextNatName.Text.Trim()
    End Sub

    Protected Overrides Function CanFetchOnLoad() As Boolean
        Return False
    End Function

    Private Sub UpdateExtStatus()
        If LabExtStatus Is Nothing Then Return
        Dim Ext = ModExt.GetInfo("com.tyw.frp.natapp")
        If ModFrp.FrpNatAppExtensionLoaded() Then
            LabExtStatus.Text = "拓展状态：已加载（" & If(Ext IsNot Nothing, Ext.Version, "1.0.0") & "，联网能力已启用）"
            BtnLoadExt.Text = "重新加载拓展"
        ElseIf Ext IsNot Nothing AndAlso Ext.State = ExtState.Error Then
            LabExtStatus.Text = "拓展状态：加载失败（" & Ext.ErrorMessage & "）"
            BtnLoadExt.Text = "重新安装拓展"
        Else
            LabExtStatus.Text = "拓展状态：未安装（点击右侧联网下载闭源拓展包）"
            BtnLoadExt.Text = "联网加载拓展"
        End If
    End Sub

    Private Sub BtnLoadExt_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnLoadExt.Click
        BtnLoadExt.IsEnabled = False
        RunInNewThread(Sub()
                        Try
                            Dim Label = ModFrp.FrpInstallLinkExtension("com.tyw.frp.natapp")
                            RunInUi(Sub()
                                        UpdateExtStatus()
                                        Hint("NatApp 拓展已加载：" & Label, Log:=False)
                                        FetchTunnels(False, False)
                                        FrmFrpHub?.UpdateExtensions()
                                    End Sub)
                        Catch ex As Exception
                            Logger.Warn(ex, "加载 NatApp 拓展失败")
                            RunInUi(Sub() MyMsgBox("加载 NatApp 拓展失败：" & ex.Message, "NatApp 拓展", "确定"))
                        Finally
                            RunInUi(Sub() BtnLoadExt.IsEnabled = True)
                        End Try
                    End Sub, "NatApp Ext Install")
    End Sub

    Private Sub BtnSave_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSave.Click
        SaveConfig()
        Hint("NatApp 配置已保存", Log:=False)
    End Sub

    Private Sub InitCommonPanel() Handles Me.Initialized
        InitCommon(PanCommon)
    End Sub

End Class
