Public Class PageFrpChml
    Inherits PageFrpBase

    Protected Overrides ReadOnly Property CurrentProvider As FrpProvider
        Get
            Return FrpProvider.ChmlFrp
        End Get
    End Property
    Protected Overrides ReadOnly Property ShowDomainField As Boolean
        Get
            Return True
        End Get
    End Property
    Protected Overrides ReadOnly Property CreateSectionTitle As String
        Get
            Return "创建 CHMLFrp 隧道（POST /create_tunnel）"
        End Get
    End Property

    Protected Overrides Sub LoadProviderUi()
        TextToken.Text = If(Config.Token, "")
        TextChmlNode.Text = If(Config.ChmlNode, "")
        TextChmlNames.Text = If(Config.ChmlTunnelNames, "")
    End Sub

    Protected Overrides Sub SaveProviderUi()
        Config.Token = TextToken.Text.Trim()
        Config.ChmlNode = TextChmlNode.Text.Trim()
        Config.ChmlTunnelNames = TextChmlNames.Text.Trim()
    End Sub

    Protected Overrides Function FetchNodes() As List(Of JObject)
        Return ModFrp.FrpFetchChmlNodes(Config)
    End Function

    Private Sub BtnSave_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSave.Click
        SaveConfig()
        Hint("CHMLFrp 配置已保存", Log:=False)
    End Sub

    Private Sub InitCommonPanel() Handles Me.Initialized
        InitCommon(PanCommon)
    End Sub

End Class
