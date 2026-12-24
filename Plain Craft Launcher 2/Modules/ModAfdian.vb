Imports System.Collections.Generic
Imports System.Text
Imports Newtonsoft.Json.Linq

''' <summary>
''' 爱发电解锁：只认订单号（out_trade_no）。
''' 订单号只有买家本人能在爱发电后台看到，所以不会被别人抄去解锁；
''' 档位判断、订单是否已付款，都由服务端拿创作者 token 查官方接口完成。
''' </summary>
Friend Module ModAfdian

#Region "配置"

    ''' <summary>自建校验接口的地址，固定一个。</summary>
    Private Const AfdianCheckHost As String = "https://pcl.kajiuli.cn"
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
        '注意：参数名不能和字段同名（VB 不区分大小写，会和字段自我赋值），所以这里用 PlanKey / PlanName / PlanThemes
        Friend Sub New(PlanKey As String, PlanName As String, PlanThemes As Integer())
            Me.PlanId = PlanKey
            Me.DisplayName = PlanName
            Me.Themes = PlanThemes
        End Sub
    End Class

    ''' <summary>
    ''' 三个档位。改档位与主题的对应关系只改这里。
    ''' 尝鲜档 ¥5.20：只给下一个版本，之后不再更新，也不解锁主题。
    ''' 奶茶档 ¥13.14：持续更新 + 普通隐藏主题 + 秋仪金皮肤。
    ''' 咖啡档 ¥21.00：永久，全部内容。
    ''' </summary>
    Friend ReadOnly AfdianPlans As AfdianPlan() = {
        New AfdianPlan("981173ea2aad11f18e4052540025c377", "尝鲜档 ¥5.20（只给下一个版本）", New Integer() {}),
        New AfdianPlan("45cb030e29ee11f1beb35254001e7c00", "奶茶档 ¥13.14（持续更新 + 普通隐藏主题 + 秋仪金）", New Integer() {6, 7, 10, 11, 12, 13, 14, 28}),
        New AfdianPlan("f1bf65c22aae11f187a552540025c377", "咖啡档 ¥21.00（永久，全部内容）", New Integer() {6, 7, 10, 11, 12, 13, 14, 25, 26, 27, 28})
    }

    ''' <summary>开发者模拟的档位（只能由开发者身份设置，不是真实赞助）。</summary>
    Friend ReadOnly Property DevPlanId As String
        Get
            If Not ModGithub.GithubDeveloper Then Return ""
            Return Settings.Get(Of String)("SecretDevPlanId")
        End Get
    End Property

    ''' <summary>是否奶茶档及以上（含奶茶、咖啡）；开发者身份也算，方便测试。</summary>
    Friend ReadOnly Property PlanAtLeastMilkTea As Boolean
        Get
            If DevPlanId <> "" Then Return IsMilkTeaOrAbove(DevPlanId)
            If DonationUnlocked Then
                '早期只记了「已解锁」没记档位的订单，按最高档放行
                If DonationPlanId = "" Then Return True
                Return IsMilkTeaOrAbove(DonationPlanId)
            End If
            Return ModGithub.GithubDeveloper
        End Get
    End Property

    ''' <summary>只要赞助过一次（任何档位、是否过期）就永久为真，用来放行铁杆粉。</summary>
    Friend ReadOnly Property EverSponsored As Boolean
        Get
            Return Settings.Get(Of Boolean)("SecretAfdianEverSponsored")
        End Get
    End Property

    ''' <summary>活跃橙需要最近 30 天里用满这么多天。</summary>
    Friend Const ActiveDaysRequired As Integer = 20
    Private Const ActiveDaysKey As String = "SecretActiveDays"

    ''' <summary>记下今天用过启动器，只保留最近 30 天的记录。</summary>
    Friend Sub MarkActiveToday()
        Try
            Dim Today As String = Date.Now.ToString("yyyyMMdd")
            Dim Kept As New List(Of String)
            For Each Item As String In RecentActiveDayList()
                Kept.Add(Item)
            Next
            If Not Kept.Contains(Today) Then Kept.Add(Today)
            Settings.Set(ActiveDaysKey, String.Join(",", Kept))
        Catch ex As Exception
            Logger.Warn(ex, "记录活跃天数失败")
        End Try
    End Sub

    ''' <summary>最近 30 天里用过启动器的日期列表。</summary>
    Private Function RecentActiveDayList() As List(Of String)
        Dim Result As New List(Of String)
        Dim Raw As String = Settings.Get(Of String)(ActiveDaysKey)
        If String.IsNullOrWhiteSpace(Raw) Then Return Result
        Dim Limit As Date = Date.Now.Date.AddDays(-29)
        For Each Item As String In Raw.Split(New Char() {","c})
            Dim Text As String = Item.Trim()
            If Text = "" Then Continue For
            Dim Parsed As Date
            If Date.TryParseExact(Text, "yyyyMMdd", Globalization.CultureInfo.InvariantCulture,
                                  Globalization.DateTimeStyles.None, Parsed) AndAlso Parsed >= Limit Then
                Result.Add(Text)
            End If
        Next
        Return Result
    End Function

    ''' <summary>最近 30 天里用过启动器的天数（今天算一天）。</summary>
    Friend ReadOnly Property ActiveDays As Integer
        Get
            Return RecentActiveDayList().Count
        End Get
    End Property

    ''' <summary>活跃橙是否可用：活跃天数够了，或本身就是开发者（方便自己试）。</summary>
    Friend ReadOnly Property ActiveThemeUnlocked As Boolean
        Get
            Return ActiveDays >= ActiveDaysRequired OrElse ModGithub.GithubDeveloper
        End Get
    End Property

    ''' <summary>奶茶档 ¥13.14 与咖啡档 ¥21.00 的档位 ID。</summary>
    Private Function IsMilkTeaOrAbove(PlanId As String) As Boolean
        Return PlanId = "45cb030e29ee11f1beb35254001e7c00" OrElse PlanId = "f1bf65c22aae11f187a552540025c377"
    End Function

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
                .Text = Plan.DisplayName & "（" & If(Plan.Themes.Length = 0, "不解锁主题", "解锁 " & ThemesText(Plan.Themes)) & "）",
                .Checked = (Plan.PlanId = DevPlanId)
            })
        Next
        '最后一项是「开发者」本身：不模拟任何赞助档位，用来从模拟状态改回来
        Choices.Add(New MyRadioBox With {
            .Text = "开发者（不模拟档位，恢复真实身份）",
            .Checked = (DevPlanId = "")
        })
        Dim Selected As Integer? = MyMsgBoxSelect(Choices, "选择一个档位来模拟（仅开发者可见）", "模拟", "取消")
        If Selected Is Nothing Then Return
        If Selected.Value = AfdianPlans.Length Then
            DevPlanClear()
            RefreshSkin3DGate()
            Hint("已切回开发者身份（不再模拟赞助档位）", HintType.Green)
            RunInUi(Sub() FrmMain.PageChange(FormMain.PageType.Setup, FormMain.PageSubType.SetupUI))
            Return
        End If
        Dim Picked As AfdianPlan = AfdianPlans(Selected.Value)
        Settings.Set("SecretDevPlanId", Picked.PlanId)
        RefreshSkin3DGate()
        Hint($"已模拟档位「{Picked.DisplayName}」，{If(Picked.Themes.Length = 0, "不解锁主题", "解锁：" & ThemesText(Picked.Themes))}", HintType.Green)
        RunInUi(Sub() FrmMain.PageChange(FormMain.PageType.Setup, FormMain.PageSubType.SetupUI))
    End Sub

    ''' <summary>档位变了，顺手刷新启动页右侧 3D 模型显不显示（不用重启启动器）。</summary>
    Friend Sub RefreshSkin3DGate()
        RunInUi(Sub()
                    Try
                        If FrmLaunchRight IsNot Nothing Then FrmLaunchRight.Skin3D.RefreshPlanGate()
                    Catch
                    End Try
                End Sub)
    End Sub

    ''' <summary>把主题编号翻译成名字，提示里用。</summary>
    Private Function ThemesText(Themes As Integer()) As String
        If Themes Is Nothing OrElse Themes.Length = 0 Then Return "无"
        Dim Names As New List(Of String)
        For Each Value As Integer In Themes
            Select Case Value
                Case 6
                    Names.Add("铁杆粉")
                Case 7
                    Names.Add("神秘紫")
                Case 10
                    Names.Add("跳票红")
                Case 11
                    Names.Add("极客蓝")
                Case 12
                    Names.Add("滑稽彩")
                Case 13
                    Names.Add("欧皇彩")
                Case 14
                    Names.Add("自定义")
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

    Private Const OrderNoKey As String = "SecretAfdianOrderNo"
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

    ''' <summary>本地记住的档位 ID（哪一件商品的订单）。</summary>
    Friend ReadOnly Property DonationPlanId As String
        Get
            Return Settings.Get(Of String)("SecretAfdianPlanId")
        End Get
    End Property

    ''' <summary>当前档位能解锁的主题；没记到档位就按全部放行，兼容早期已核验的订单。</summary>
    Friend ReadOnly Property DonationThemes As Integer()
        Get
            If Not DonationUnlocked Then Return New Integer() {}
            Dim CurrentId As String = DonationPlanId
            If CurrentId = "" Then Return New Integer() {6, 7, 10, 11, 12, 13, 14, 25, 26, 27, 28}
            For Each Plan As AfdianPlan In AfdianPlans
                If Plan.PlanId = CurrentId Then Return Plan.Themes
            Next
            Return New Integer() {6, 7, 10, 11, 12, 13, 14, 25, 26, 27, 28}
        End Get
    End Property

    ''' <summary>本地记住的订单号。</summary>
    Friend ReadOnly Property AfdianOrderNo As String
        Get
            Return Settings.Get(Of String)(OrderNoKey)
        End Get
    End Property

#End Region

#Region "解锁流程"

    '校验结果
    Private Const UnlockOk As Integer = 1
    Private Const UnlockNotFound As Integer = 0
    Private Const UnlockRejected As Integer = 2
    Private Const UnlockError As Integer = -1

    ''' <summary>点「我已赞赏解锁」：填爱发电订单号，交给服务端核对。</summary>
    Friend Sub AfdianUnlockInteractive()
        Dim Answer As String = MyMsgBoxInput("输入订单号解锁",
            "打开爱发电「我的 → 订单」，复制那笔赞助的订单号（一串 20 位左右的字符）。" & vbCrLf &
            "订单号只有你自己能看到，别人拿到你的订单号也能解锁，所以别发出去。如果查到了将会封禁你的赞助功能。" & vbCrLf & vbCrLf &
            "还没赞助？留空点确定，我给你打开赞助页面。",
            "", Nothing, "订单号（可留空）")
        If Answer Is Nothing Then Return
        Dim OrderNo As String = NormalizeOrderNo(Answer)
        If OrderNo = "" Then
            OpenWebsite(AfdianSponsorUrl)
            Return
        End If
        AfdianVerifyOrderNo(OrderNo)
    End Sub

    ''' <summary>
    ''' 从输入里抠订单号：先去掉空白和零宽字符，再取最长的一段字母数字。
    ''' 这样直接粘整段订单页文字也能用。
    ''' </summary>
    Friend Function NormalizeOrderNo(Text As String) As String
        If Text Is Nothing Then Return ""
        Dim Clean As New StringBuilder()
        For Each Ch As Char In Text
            If Char.IsWhiteSpace(Ch) OrElse Ch = ChrW(&H200B) OrElse Ch = ChrW(&HFEFF) Then Continue For
            Clean.Append(Ch)
        Next
        Dim Value As String = Clean.ToString()
        Dim Best As String = ""
        Dim Current As New StringBuilder()
        For Each Ch As Char In Value
            If Char.IsLetterOrDigit(Ch) Then
                Current.Append(Ch)
            Else
                If Current.Length > Best.Length Then Best = Current.ToString()
                Current.Clear()
            End If
        Next
        If Current.Length > Best.Length Then Best = Current.ToString()
        Return If(Best.Length >= 8, Best, Value)
    End Function

    '最近一次校验命中的档位 ID，由 AfdianCheckByServer 写回
    Private LastPlanId As String = ""

    Private Sub AfdianVerifyOrderNo(OrderNo As String)
        RunInThread(Sub()
                        Dim Status As Integer = AfdianCheckByServer(OrderNo)
                        RunInUi(Sub()
                                    Select Case Status
                                        Case UnlockOk
                                            Settings.Set(OrderNoKey, OrderNo)
                                            Settings.Set("SecretAfdianPlanId", LastPlanId)
                                            Settings.Set(UnlockKey, True)
                                            Settings.Set("SecretAfdianEverSponsored", True)
                                            RefreshSkin3DGate()
                                            Hint("订单核对通过，主题颜色已解锁", HintType.Green)
                                        Case UnlockNotFound
                                            Hint("没找到这个订单号，检查一下有没有复制完整", HintType.Red)
                                        Case UnlockRejected
                                            Settings.Set(UnlockKey, False)
                                            Hint("这个订单还没付款，或者不属于可解锁的赞助档位", HintType.Red)
                                        Case Else
                                            Hint("连不上服务器，检查一下网络再试", HintType.Red)
                                    End Select
                                End Sub)
                    End Sub)
    End Sub

    ''' <summary>
    ''' 问自建接口，返回 UnlockOk / UnlockNotFound / UnlockRejected / UnlockError。
    ''' </summary>
    Private Function AfdianCheckByServer(OrderNo As String) As Integer
        Try
            Dim Result As String = NetRequestByClientRetry(AfdianCheckHost & "/api/afdian-check", HttpMethod.Post,
                                                           Content:="order_no=" & Uri.EscapeDataString(OrderNo),
                                                           ContentType:="application/x-www-form-urlencoded",
                                                           RequireJson:=True)
            Dim json As JObject = JObject.Parse(Result)
            Dim ok = json("ok")
            If ok IsNot Nothing AndAlso ok.Type = JTokenType.Boolean Then
                If ok.Value(Of Boolean)() Then
                    LastPlanId = If(json("plan_id")?.ToString(), "")
                    Return UnlockOk
                End If
                Dim Msg As String = If(json("msg")?.ToString(), "")
                Return If(Msg = "unpaid" OrElse Msg = "plan mismatch", UnlockRejected, UnlockNotFound)
            End If
            Logger.Warn($"校验接口返回看不懂的内容：{Result}")
        Catch ex As Exception
            Logger.Warn(ex, $"校验接口 {AfdianCheckHost} 连不上")
        End Try
        Return UnlockError
    End Function

    ''' <summary>启动时静默复验一次；连不上就保持原状，避免断网把人踢回未解锁。</summary>
    Friend Sub AfdianRefreshUnlock()
        Dim OrderNo As String = AfdianOrderNo
        If OrderNo = "" Then Return
        RunInThread(Sub()
                        Select Case AfdianCheckByServer(OrderNo)
                            Case UnlockNotFound, UnlockRejected
                                If DonationUnlocked Then
                                    Settings.Set(UnlockKey, False)
                                    Logger.Info("订单号复验没通过，解锁取消")
                                End If
                            Case UnlockOk
                                If LastPlanId <> "" Then Settings.Set("SecretAfdianPlanId", LastPlanId)
                                If Not DonationUnlocked Then Settings.Set(UnlockKey, True)
                        End Select
                    End Sub)
    End Sub

    ''' <summary>清除本地订单号与解锁标记。</summary>
    Friend Sub AfdianSignOut()
        Settings.Set(OrderNoKey, "")
        Settings.Set("SecretAfdianPlanId", "")
        Settings.Set(UnlockKey, False)
        RefreshSkin3DGate()
        Hint("已解除爱发电绑定", HintType.Blue)
    End Sub

#End Region

End Module
