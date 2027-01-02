Public Class PageFrpMeFrp
    Inherits PageFrpBase

    Protected Overrides ReadOnly Property CurrentProvider As FrpProvider
        Get
            Return FrpProvider.MeFrp
        End Get
    End Property
    Protected Overrides ReadOnly Property ShowDomainField As Boolean
        Get
            Return True
        End Get
    End Property
    Protected Overrides ReadOnly Property CreateSectionTitle As String
        Get
            Return "创建 ME Frp 隧道（POST /auth/proxy/create）"
        End Get
    End Property

    Protected Overrides Sub LoadProviderUi()
        TextToken.Text = If(Config.Token, "")
    End Sub

    Protected Overrides Sub SaveProviderUi()
        Config.Token = TextToken.Text.Trim()
    End Sub

    Protected Overrides Function FetchNodes() As List(Of JObject)
        Return ModFrp.FrpFetchMeFrpNodes(Config)
    End Function

    Private Sub BtnSave_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSave.Click
        SaveConfig()
        Hint("ME Frp 配置已保存", Log:=False)
    End Sub

    Private Sub InitCommonPanel() Handles Me.Initialized
        InitCommon(PanCommon)
    End Sub

End Class
