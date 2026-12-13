Imports System.Collections.Generic
Imports System.Text
Imports Newtonsoft.Json.Linq

''' <summary>
''' 爱发电解锁：直接读爱发电的公开赞助者名单，不需要登录、不需要 API token、不需要自建服务器。
''' 名单里只有 user_id 和昵称，没有档位和有效期，所以只判断"赞助过没有"。
''' 想让档位精确、按月失效，得换成官方 query-sponsor 接口（要创作者 token，必须放服务器上）。
''' </summary>
Friend Module ModAfdian

#Region "配置"

    ''' <summary>爱发电公开赞助者名单接口（无需鉴权）。</summary>
    Private Const AfdianSponsorListUrl As String = "https://afdian.com/api/creator/get-sponsors"
    ''' <summary>创作者的 user_id，用来查这份名单。</summary>
    Private Const AfdianCreatorId As String = "e413149630dc11ef811a5254001e7c00"
    ''' <summary>自建校验接口的域名，按顺序试：主域名挂了自动用备用。</summary>
    Private ReadOnly AfdianCheckHosts As String() = {
        "https://pcl.57016298.xyz",
        "https://pcl.kajiuli.cn"
    }
    ''' <summary>赞助主页。</summary>
    Friend Const AfdianSponsorUrl As String = "https://afdian.com/a/kajiuli"
    ''' <summary>解锁档位的下单链接。</summary>
    Friend Const AfdianRequiredItemUrl As String = "https://afdian.com/item/981173ea2aad11f18e4052540025c377"

#End Region

#Region "档位"

    ''' <summary>一个赞助档位：对应爱发电方案/商品 ID，以及它能解锁哪些主题（UiLauncherTheme 的值）。</summary>
    Friend Class AfdianPlan
        Friend PlanId As String
        Friend DisplayName As String
        Friend Themes As Integer()
        Friend Sub New(id As String, name As String, themes As Integer())
            PlanId = id
            DisplayName = name
            Themes = themes
        End Sub
    End Class

    ''' <summary>三个档位。改档位与主题的对应关系只改这里。</summary>
    Friend ReadOnly AfdianPlans As AfdianPlan() = {
        New AfdianPlan("2dba9af276d011f1b1935254001e7c00", "15 元/月订阅", New Integer() {25, 26}),
        New AfdianPlan("f1bf65c22aae11f187a552540025c377", "PCL OS 商品（15 元）", New Integer() {25, 26, 27}),
        New AfdianPlan("45cb030e29ee11f1beb35254001e7c00", "秋仪金 皮肤", New Integer() {28})
    }

    ''' <summary>开发者模拟的档位（只能由开发者身份设置，不是真实赞助）。</summary>
    Friend ReadOnly Property DevPlanId As String
        Get
            If Not ModGithub.GithubDeveloper Then Return ""
            Return Settings.Get(Of String)("SecretDevPlanId")
        End Get
    End Property

    ''' <summary>开发者模拟档位能解锁的主题列表。</summary>
    Friend ReadOnly Property DevPlanThemes As Integer()
        Get
            Dim CurrentId As String = DevPlanId
            If CurrentId = "" Then Return New Integer() {}
            For Each Plan As AfdianPlan In AfdianPlans
                If Plan.PlanId = CurrentId Then Return Plan.Themes
            Next
            Return New Integer() {}
        End Get
    End Property

    ''' <summary>开发者选一个档位来模拟，用来测试不同档位解锁不同主题。</summary>
    Friend Sub DevPlanInteractive()
        If Not ModGithub.GithubDeveloper Then
            Hint("先点「我是开发者」完成 GitHub 验证", HintType.Red)
            Return
        End If
        Dim Choices As New List(Of IMyRadio)
        For Each Plan As AfdianPlan In AfdianPlans
            Choices.Add(New MyRadioBox With {
                .Text = Plan.DisplayName & "（解锁 " & ThemesText(Plan.Themes) & "）",
                .Checked = (Plan.PlanId = DevPlanId)
            })
        Next
        Dim Selected As Integer? = MyMsgBoxSelect(Choices, "选择一个档位来模拟（仅开发者可见）", "模拟", "取消")
        If Selected Is Nothing Then Return
        Dim Picked As AfdianPlan = AfdianPlans(Selected.Value)
        Settings.Set("SecretDevPlanId", Picked.PlanId)
        Hint($"已模拟档位「{Picked.DisplayName}」，解锁：{ThemesText(Picked.Themes)}", HintType.Green)
        RunInUi(Sub() FrmMain.PageChange(FormMain.PageType.Setup, FormMain.PageSubType.SetupUI))
    End Sub

    ''' <summary>把主题编号翻译成名字，提示里用。</summary>
    Private Function ThemesText(Themes As Integer()) As String
        Dim Names As New List(Of String)
        For Each Value As Integer In Themes
            Select Case Value
                Case 25
                    Names.Add("磨砂玻璃")
                Case 26
                    Names.Add("液态玻璃")
                Case 27
                    Names.Add("土豪金")
                Case 28
                    Names.Add("秋仪金")
                Case Else
                    Names.Add("主题" & Value)
            End Select
        Next
        Return String.Join("、", Names)
    End Function

    ''' <summary>清掉开发者模拟的档位。</summary>
    Friend Sub DevPlanClear()
        Settings.Set("SecretDevPlanId", "")
    End Sub

#End Region

#Region "解锁状态"

    '身份存成 uid:xxx
    Private Const IdentityKey As String = "SecretAfdianUserId"
    Private Const UnlockKey As String = "SecretAfdianUnlocked"

    ''' <summary>主题颜色是否可用：爱发电解锁，或者通过 GitHub 验证为仓库开发者。</summary>
    Friend ReadOnly Property ThemeUnlocked As Boolean
        Get
            Return DonationUnlocked OrElse ModGithub.GithubDeveloper
        End Get
    End Property

    ''' <summary>是否已经通过爱发电解锁。</summary>
    Friend ReadOnly Property DonationUnlocked As Boolean
        Get
            Return Settings.Get(Of Boolean)(UnlockKey)
        End Get
    End Property

    ''' <summary>本地记住的身份。</summary>
    Friend ReadOnly Property AfdianIdentity As String
        Get
            Return Settings.Get(Of String)(IdentityKey)
        End Get
    End Property

#End Region

#Region "解锁流程"

    ''' <summary>点「我已赞赏解锁」：填爱发电 ID 或昵称，查公开赞助者名单。</summary>
    Friend Sub AfdianUnlockInteractive()
        Dim Answer As String = MyMsgBoxInput("我已赞赏解锁",
            "最省事：把爱发电主页链接整个粘进来（形如 afdian.com/u/xxxx），我自动提取。" & vbCrLf &
            "也可以直接填用户 ID 或昵称。" & vbCrLf & vbCrLf &
            "还没赞助？留空点确定，我给你打开赞助页面。",
            "", Nothing, "主页链接 / ID / 昵称（可留空）")
        If Answer Is Nothing Then Return
        Dim Key As String = NormalizeIdentity(Answer)
        If Key = "" Then
            OpenWebsite(AfdianSponsorUrl)
            Return
        End If
        AfdianVerifyIdentity("uid:" & Key)
    End Sub

    ''' <summary>把主页链接、带空格的输入整理成 user_id 或昵称。</summary>
    Private Function NormalizeIdentity(Text As String) As String
        If Text Is Nothing Then Return ""
        Dim Value As String = Text.Trim().TrimEnd("/"c)
        '形如 https://afdian.com/u/<id> 的链接，直接抠出 id
        Const Marker As String = "/u/"
        Dim Index As Integer = Value.IndexOf(Marker, StringComparison.OrdinalIgnoreCase)
        If Index >= 0 Then
            Dim Rest As String = Value.Substring(Index + Marker.Length)
            Dim Cut As Integer = Rest.IndexOfAny(New Char() {"?"c, "#"c, "/"c})
            If Cut >= 0 Then Rest = Rest.Substring(0, Cut)
            If Rest <> "" Then Return Rest
        End If
        Return Value
    End Function

    Private Sub AfdianVerifyIdentity(Identity As String)
        RunInThread(Sub()
                        Dim Result As Integer = AfdianCheckSponsor(Identity)
                        RunInUi(Sub()
                                    Select Case Result
                                        Case 1
                                            Settings.Set(IdentityKey, Identity)
                                            Settings.Set(UnlockKey, True)
                                            Hint("感谢支持！主题颜色已解锁", HintType.Green)
                                        Case 0
                                            Settings.Set(UnlockKey, False)
                                            Hint("没在赞助名单里找到这个账号", HintType.Red)
                                            If MyMsgBox("没找到你。" & vbCrLf & vbCrLf &
                                                        "可能是填的名字和爱发电不一致（昵称改过就对不上了），改成填用户 ID 再试一次通常就好了。" & vbCrLf &
                                                        "要去赞助页面看看吗？",
                                                        "还没解锁", "去看看", "算了") = 1 Then OpenWebsite(AfdianSponsorUrl)
                                        Case Else
                                            Hint("连不上爱发电，检查一下网络再试", HintType.Red)
                                    End Select
                                End Sub)
                    End Sub)
    End Sub

    ''' <summary>
    ''' 在公开赞助者名单里找这个账号。
    ''' 返回 1 = 找到，0 = 没有，-1 = 连不上。
    ''' </summary>
    Private Function AfdianCheckSponsor(Identity As String) As Integer
        Dim Key As String = If(Identity.StartsWith("uid:"), Identity.Substring(4), Identity)
        If Key = "" Then Return 0
        '先问自己的接口，那里能认档位和有效期
        Dim ServerResult As Integer = AfdianCheckByServer(Key)
        If ServerResult >= 0 Then Return ServerResult
        '接口挂了就退回公开名单，只判断赞助过没有
        Return AfdianCheckByPublicList(Key)
    End Function

    ''' <summary>
    ''' 问自建接口：1 = 已解锁，0 = 没有，-1 = 连不上。
    ''' 两个域名背后是同一套服务、同一份数据，所以只在「连不上」时才换备用域名：
    ''' 只要主域名正常返回了结果（哪怕是"没查到"），就直接用这个结果，不再问第二台。
    ''' </summary>
    Private Function AfdianCheckByServer(Key As String) As Integer
        For Each Host As String In AfdianCheckHosts
            Try
                Dim Result As String = NetRequestByClientRetry(Host & "/api/afdian-check", HttpMethod.Post,
                                                               Content:="uid=" & Uri.EscapeDataString(Key),
                                                               ContentType:="application/x-www-form-urlencoded",
                                                               RequireJson:=True)
                Dim json As JObject = JObject.Parse(Result)
                Dim ok = json("ok")
                If ok IsNot Nothing AndAlso ok.Type = JTokenType.Boolean Then Return If(ok.Value(Of Boolean)(), 1, 0)
                Logger.Warn($"校验接口返回看不懂的内容：{Result}")
            Catch ex As Exception
                Logger.Warn(ex, $"校验接口 {Host} 连不上，尝试下一个域名")
            End Try
        Next
        Return -1
    End Function

    ''' <summary>翻公开赞助者名单。</summary>
    Private Function AfdianCheckByPublicList(Key As String) As Integer
        Try
            For Page As Integer = 1 To 20 '一页 10 个，最多翻 200 人
                Dim Url As String = $"{AfdianSponsorListUrl}?user_id={AfdianCreatorId}&page={Page}&per_page=10"
                Dim Result As String = NetRequestByClientRetry(Url, RequireJson:=True)
                Dim json As JObject = JObject.Parse(Result)
                If If(json("ec")?.ToString(), "") <> "200" Then Return -1
                Dim SponsorList As JToken = json("data")?("list")
                If SponsorList Is Nothing OrElse SponsorList.Type <> JTokenType.Array Then Exit For
                For Each Item As JToken In SponsorList
                    Dim ItemId As String = If(Item("user_id")?.ToString(), "")
                    Dim ItemName As String = If(Item("name")?.ToString(), "")
                    If ItemId.Equals(Key, StringComparison.OrdinalIgnoreCase) OrElse
                       ItemName.Equals(Key, StringComparison.OrdinalIgnoreCase) Then Return 1
                Next
                If SponsorList.Count = 0 Then Exit For
                If If(json("data")?("has_more")?.ToString(), "0") <> "1" Then Exit For
            Next
            Return 0
        Catch ex As Exception
            Logger.Warn(ex, "查询爱发电赞助名单失败")
            Return -1
        End Try
    End Function

    ''' <summary>启动时静默复验一次；连不上就保持原状，避免断网把人踢回未解锁。</summary>
    Friend Sub AfdianRefreshUnlock()
        If AfdianIdentity = "" Then Return
        RunInThread(Sub()
                        Select Case AfdianCheckSponsor(AfdianIdentity)
                            Case 0
                                If DonationUnlocked Then
                                    Settings.Set(UnlockKey, False)
                                    Logger.Info("爱发电赞助名单里已没有该账号，解锁取消")
                                End If
                            Case 1
                                If Not DonationUnlocked Then Settings.Set(UnlockKey, True)
                        End Select
                    End Sub)
    End Sub

    ''' <summary>清除本地身份与解锁标记。</summary>
    Friend Sub AfdianSignOut()
        Settings.Set(IdentityKey, "")
        Settings.Set(UnlockKey, False)
        Hint("已解除爱发电绑定", HintType.Blue)
    End Sub

#End Region

End Module