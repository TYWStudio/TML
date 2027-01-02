Public Class PageFrpCustom
    Inherits PageFrpBase

    Protected Overrides ReadOnly Property CurrentProvider As FrpProvider
        Get
            Return FrpProvider.Custom
        End Get
    End Property
    Protected Overrides ReadOnly Property ShowNodeField As Boolean
        Get
            Return False
        End Get
    End Property
    Protected Overrides ReadOnly Property CreateSectionTitle As String
        Get
            Return "新建自定义隧道（生成本地 frpc 配置）"
        End Get
    End Property

    Protected Overrides Sub LoadProviderUi()
        TextServer.Text = If(Config.ServerAddress, "")
        TextServerPort.Text = If(Config.ServerPort > 0, Config.ServerPort.ToString(), "7000")
        TextToken.Text = If(Config.Token, "")
        TextUser.Text = If(Config.User, "")
        LabFrpc.Text = "客户端：" & If(File.Exists(ModFrp.FrpDefaultFrpcPath(CurrentProvider)), "已就绪（启动自动更新）", "启动时自动从服务端下载")
    End Sub

    Protected Overrides Sub SaveProviderUi()
        Config.ServerAddress = TextServer.Text.Trim()
        Dim P As Integer
        Config.ServerPort = If(Integer.TryParse(TextServerPort.Text.Trim(), P), P, 7000)
        Config.Token = TextToken.Text.Trim()
        Config.User = TextUser.Text.Trim()
    End Sub

    Private Sub BtnSave_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSave.Click
        SaveConfig()
        Hint("自定义 FRP 配置已保存，frpc 将在启动时自动从服务端下载", Log:=False)
    End Sub

    Private Sub InitCommonPanel() Handles Me.Initialized
        InitCommon(PanCommon)
    End Sub

End Class
