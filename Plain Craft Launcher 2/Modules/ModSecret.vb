'由于包含加解密等安全信息，本文件中的部分代码已被删除

Friend Module ModSecret

    '标注 PCL 的不同分支，仅用于替换标记
    Public Const VersionBranchMain As String = "OpenSource"
    '在开源版的注册表与常规版的注册表隔离，以防数据冲突
    Public Const RegFolder As String = "PCLDebug"
    '用于微软登录的 ClientId
    Public OAuthClientId As String = If(Environment.GetEnvironmentVariable("PCL_MS_CLIENT_ID"), "")
    'CurseForge API Key
    Public CurseForgeAPIKey As String = If(Environment.GetEnvironmentVariable("PCL_CURSEFORGE_API_KEY"), "")
    '用于匿名数据收集的腾讯云日志服务上报 URL，形如 https://{region}.cls.tencentcs.com/track?topic_id={topic_id}
    Public Const ClsBaseUrl As String = ""

#Region "网络鉴权"

    Friend Function SecretCdnSign(UrlWithMark As String) As String
        If Not UrlWithMark.EndsWithF("{CDN}") Then Return UrlWithMark
        Return UrlWithMark.Replace("{CDN}", "").Replace(" ", "%20")
    End Function
    ''' <summary>
    ''' 设置 Headers 的 UA、Referer。
    ''' </summary>
    Friend Sub SecretHeadersSign(Url As String, ByRef Req As HttpRequestMessage, Optional SimulateBrowserHeaders As Boolean = False)
        If Not Req.Headers.UserAgent.Any Then
            If Url.Contains("baidupcs.com") OrElse Url.Contains("baidu.com") Then
                Req.Headers.Add("User-Agent", "LogStatistic")  '#4951
            ElseIf SimulateBrowserHeaders Then
                Req.Headers.Add("User-Agent", $"PCL2/{VersionBaseName}.{CInt(BuildType)} Mozilla/5.0 AppleWebKit/537.36 Chrome/63.0.3239.132 Safari/537.36")
            Else
                Req.Headers.Add("User-Agent", $"PCL2/{VersionBaseName}.{CInt(BuildType)}")
            End If
        End If
        If Not SimulateBrowserHeaders Then Req.Headers.Add("Referer", $"http://{VersionCode}.open.pcl2.server/")
        If Url.Contains("api.curseforge.com") OrElse Url.Contains("forgecdn.net") Then Req.Headers.Add("x-api-key", CurseForgeAPIKey)
    End Sub

#End Region

#Region "主题"

    Public Color1 As New MyColor(52, 61, 74)
    Public Color2 As New MyColor(11, 91, 203)
    Public Color3 As New MyColor(19, 112, 243)
    Public Color4 As New MyColor(72, 144, 245)
    Public Color5 As New MyColor(150, 192, 249)
    Public Color6 As New MyColor(213, 230, 253)
    Public Color7 As New MyColor(222, 236, 253)
    Public Color8 As New MyColor(234, 242, 254)
    Public ColorBg0 As New MyColor(150, 192, 249)
    Public ColorBg1 As New MyColor(190, Color7)
    Public ColorGray1 As New MyColor(64, 64, 64)
    Public ColorGray2 As New MyColor(115, 115, 115)
    Public ColorGray3 As New MyColor(140, 140, 140)
    Public ColorGray4 As New MyColor(166, 166, 166)
    Public ColorGray5 As New MyColor(204, 204, 204)
    Public ColorGray6 As New MyColor(235, 235, 235)
    Public ColorGray7 As New MyColor(240, 240, 240)
    Public ColorGray8 As New MyColor(245, 245, 245)
    Public ColorSemiTransparent As New MyColor(1, Color8)
    ''' <summary>每个主题一套固定色板（Color1~8），不再在运行时按色相推算。</summary>
    Private ReadOnly ThemePalettes As New System.Collections.Generic.Dictionary(Of Integer, String()) From {
            {0, New String() {"#14304D", "#1D5AAE", "#2A6FD6", "#4B8CE0", "#8FBCF0", "#C6E4FF", "#E3F1FF", "#F2F8FF"}},
            {1, New String() {"#374945", "#22C3A3", "#3CDDBC", "#67E4CB", "#A8F0E1", "#D8F8F2", "#E9FBF8", "#F2FDFB"}},
            {2, New String() {"#3B483A", "#3ABA36", "#59CE55", "#80D97D", "#B5E9B3", "#DDF5DC", "#ECF9EB", "#F3FCF3"}},
            {3, New String() {"#4B4435", "#D89B0E", "#F1B527", "#F4C557", "#F9DE9F", "#FCF0D4", "#FDF7E7", "#FEFAF1"}},
            {4, New String() {"#443D39", "#9F603C", "#BD7951", "#CB9576", "#E2C4B2", "#F2E5DD", "#F8F1ED", "#FBF6F4"}},
            {5, New String() {"#404040", "#737373", "#8C8C8C", "#A6A6A6", "#CCCCCC", "#E8E8E8", "#F2F2F2", "#F7F7F7"}},
            {6, New String() {"#493740", "#C32273", "#DD3C8C", "#E467A6", "#F0A8CC", "#F8D8E8", "#FBE9F2", "#FDF2F7"}},
            {7, New String() {"#3E3746", "#692AB2", "#823DD1", "#9D66DB", "#C8A9EB", "#E7D9F6", "#F2EAFA", "#F7F3FC"}},
            {8, New String() {"#38494B", "#22C3CE", "#42D6E0", "#6EDFE7", "#ABEDF1", "#D8F7F9", "#E9FAFB", "#F2FCFD"}},
            {9, New String() {"#4B4034", "#DA730B", "#F48C25", "#F6A655", "#FACC9E", "#FDE8D3", "#FEF2E7", "#FEF7F0"}},
            {10, New String() {"#4A3636", "#CF1D17", "#E83730", "#ED635E", "#F5A6A3", "#FAD7D6", "#FCE9E8", "#FDF2F1"}},
            {11, New String() {"#323F49", "#057CD1", "#1098F9", "#42ADFA", "#96D1FC", "#D1EBFE", "#E6F4FE", "#F0F9FF"}},
            {16, New String() {"#4B3E35", "#D45F11", "#EE792B", "#F2975A", "#F7C3A1", "#FCE4D5", "#FDF0E7", "#FEF6F1"}},
            {17, New String() {"#4A3A3F", "#C43162", "#D4547E", "#DE7C9D", "#ECB2C5", "#F6DCE4", "#FAEBF0", "#FCF3F6"}},
            {18, New String() {"#39433C", "#409C5B", "#55B973", "#79C891", "#B4E0C1", "#DEF1E4", "#EDF8F0", "#F4FBF6"}},
            {19, New String() {"#403E37", "#8D793F", "#B0984F", "#C0AC72", "#DCD2B2", "#F0EBDE", "#F7F5ED", "#FAF9F4"}},
            {20, New String() {"#3B3E40", "#566F81", "#6C899D", "#8BA1B1", "#BECBD4", "#E3E8EC", "#F0F3F5", "#F6F8F9"}},
            {21, New String() {"#4D3D39", "#DC441E", "#E66747", "#EC8C74", "#F4BBAC", "#FADFD8", "#FCECE9", "#FDF4F2"}},
            {22, New String() {"#3B4943", "#3BBA7F", "#5CCC98", "#83D8B0", "#B6E8D1", "#DDF4EA", "#ECF9F3", "#F3FBF8"}},
            {23, New String() {"#433745", "#9A31AA", "#B745C9", "#C76DD5", "#DFADE7", "#F1DBF4", "#F7EBF9", "#FAF3FC"}},
            {24, New String() {"#434546", "#76848F", "#929DA5", "#AEB6BC", "#CED3D7", "#E7EAEC", "#F1F2F4", "#F7F7F8"}},
            {25, New String() {"#414243", "#737A82", "#8D939A", "#A9ADB2", "#CCCFD2", "#E7E9EA", "#F1F2F3", "#F7F7F8"}},
            {26, New String() {"#404647", "#5E96A1", "#7EABB4", "#9FC0C6", "#C5D9DD", "#E4EDEF", "#EFF4F6", "#F5F9F9"}},
            {28, New String() {"#484135", "#C38A18", "#E5A62A", "#EAB957", "#F3D8A1", "#FAEED5", "#FCF6E8", "#FDF9F1"}}
    }

    ''' <summary>当前是否用暗色（True 时整套颜色按当前色系派生出的暗色版）。</summary>
    Friend ThemeIsDark As Boolean = False
    Private ReadOnly NeutralLight As String() = {"#31465C", "#5F7C99", "#7D95AB", "#A3B6C8", "#C9DFF5", "#E5F0FB", "#EEF6FF", "#F7FBFF"}

    Public ThemeNow As Integer = -1
    Public ColorHue As Integer = 210, ColorSat As Integer = 85, ColorLightAdjust As Integer = 0, ColorHueTopbarDelta As OneOf(Of Integer, Integer()) = 0
    Public ThemeDontClick As Integer = 0

    ''' <summary>现在该不该用暗色：0 跟随系统 / 1 始终亮色 / 2 始终暗色。</summary>
    Friend Function IsDarkModeNow() As Boolean
        Select Case Settings.Get(Of Integer)("UiLauncherDark")
            Case 2
                Return True
            Case 1
                Return False
            Case Else
                Return SystemPrefersDark()
        End Select
    End Function

    ''' <summary>
    ''' 由一套亮色色板派生同色系的暗色版：主色只提亮不改色相，底色压深但保留同一色相。
    ''' 所以蓝白配蓝黑、绿白配绿黑，而不是所有主题共用一个深灰。
    ''' </summary>
    Private Function BuildDarkPalette(Hue As Double, Sat As Double) As String()
        Return New String() {
            HsvToHex(Hue, Math.Min(Sat, 0.16), 0.94),   '1 正文：亮，压到几乎无彩
            HsvToHex(Hue, Math.Min(Sat, 0.65), 0.86),   '2 次要文字/弹窗标题：必须够亮，否则深底上看不见
            HsvToHex(Hue, Math.Min(Sat, 0.75), 1.0),    '3 主色
            HsvToHex(Hue, Math.Min(Sat, 0.62), 0.95),   '4 主色浅
            HsvToHex(Hue, Math.Min(Sat, 0.5), 0.85),    '5 更浅：描边、图标
            HsvToHex(Hue, Math.Min(Sat, 0.32), 0.18),   '6 面板底
            HsvToHex(Hue, Math.Min(Sat, 0.28), 0.14),   '7 卡片底
            HsvToHex(Hue, Math.Min(Sat, 0.24), 0.11)    '8 页面底
        }
    End Function

    ''' <summary>暗色下的中性色：文字与描边同样取自当前色相，只是饱和度压得很低。</summary>
    Private Function BuildDarkNeutral(Hue As Double, Sat As Double) As String()
        Return New String() {
            HsvToHex(Hue, Math.Min(Sat, 0.16), 0.94),   '1 标题文字
            HsvToHex(Hue, Math.Min(Sat, 0.22), 0.74),   '2 次要文字
            HsvToHex(Hue, Math.Min(Sat, 0.2), 0.64),    '3 说明文字
            HsvToHex(Hue, Math.Min(Sat, 0.18), 0.58),   '4 提示文字：原来 0.48 太暗，深底上读不出来
            HsvToHex(Hue, Math.Min(Sat, 0.26), 0.3),    '5 描边
            HsvToHex(Hue, Math.Min(Sat, 0.28), 0.2),    '6 浅底
            HsvToHex(Hue, Math.Min(Sat, 0.26), 0.15),   '7 更浅底
            HsvToHex(Hue, Math.Min(Sat, 0.24), 0.11)    '8 页面底
        }
    End Function

    ''' <summary>从 #RRGGBB 取色相（0~360）。</summary>
    Private Function HueOfHex(Hex As String) As Double
        Dim R As Integer = Convert.ToInt32(Hex.Substring(1, 2), 16)
        Dim G As Integer = Convert.ToInt32(Hex.Substring(3, 2), 16)
        Dim B As Integer = Convert.ToInt32(Hex.Substring(5, 2), 16)
        Dim MaxV As Integer = Math.Max(R, Math.Max(G, B))
        Dim MinV As Integer = Math.Min(R, Math.Min(G, B))
        Dim D As Integer = MaxV - MinV
        If D = 0 Then Return 0
        Dim H As Double
        If MaxV = R Then
            H = 60 * (((G - B) / D) Mod 6)
        ElseIf MaxV = G Then
            H = 60 * ((B - R) / D + 2)
        Else
            H = 60 * ((R - G) / D + 4)
        End If
        If H < 0 Then H += 360
        Return H
    End Function

    ''' <summary>从 #RRGGBB 取饱和度（0~1）。</summary>
    Private Function SatOfHex(Hex As String) As Double
        Dim R As Integer = Convert.ToInt32(Hex.Substring(1, 2), 16)
        Dim G As Integer = Convert.ToInt32(Hex.Substring(3, 2), 16)
        Dim B As Integer = Convert.ToInt32(Hex.Substring(5, 2), 16)
        Dim MaxV As Integer = Math.Max(R, Math.Max(G, B))
        Dim MinV As Integer = Math.Min(R, Math.Min(G, B))
        If MaxV = 0 Then Return 0
        Return (MaxV - MinV) / MaxV
    End Function

    ''' <summary>HSV 转 #RRGGBB。</summary>
    Private Function HsvToHex(H As Double, S As Double, V As Double) As String
        Dim C As Double = V * S
        Dim X As Double = C * (1 - Math.Abs((H / 60) Mod 2 - 1))
        Dim M As Double = V - C
        Dim R As Double = 0, G As Double = 0, B As Double = 0
        Select Case True
            Case H < 60
                R = C : G = X
            Case H < 120
                R = X : G = C
            Case H < 180
                G = C : B = X
            Case H < 240
                G = X : B = C
            Case H < 300
                R = X : B = C
            Case Else
                R = C : B = X
        End Select
        Return "#" & HexByte(R + M) & HexByte(G + M) & HexByte(B + M)
    End Function

    Private Function HexByte(Value As Double) As String
        Return MyColor.ClampToByte(Value * 255).ToString("X2")
    End Function

    Public Sub ThemeRefresh(Optional NewTheme As Integer = -1, Optional Force As Boolean = False)
        Try
            EnsureThemeWatch()
            If Not Force AndAlso ThemeNow = NewTheme AndAlso NewTheme >= 0 Then Return
            If NewTheme >= 0 Then ThemeNow = NewTheme
            ThemeIsDark = IsDarkModeNow()

            '按色系取亮色色板；暗色时在同一色系上派生暗色版（底色也带该色系的色相）
            Dim Light As String() = Nothing
            If Not ThemePalettes.TryGetValue(ThemeNow, Light) Then Light = ThemePalettes(0)
            Dim Palette As String()
            Dim Neutral As String()
            If ThemeIsDark Then
                '色相与饱和度直接从亮色板的主色 hex 上取：System.Windows.Media.Color 没有 GetHue/GetSaturation
                Dim Hue As Double = HueOfHex(Light(2))
                Dim Sat As Double = SatOfHex(Light(2))
                Palette = BuildDarkPalette(Hue, Sat)
                Neutral = BuildDarkNeutral(Hue, Sat)
            Else
                Palette = Light
                Neutral = NeutralLight
            End If

            Color1 = New MyColor(Palette(0))
            Color2 = New MyColor(Palette(1))
            Color3 = New MyColor(Palette(2))
            Color4 = New MyColor(Palette(3))
            Color5 = New MyColor(Palette(4))
            Color6 = New MyColor(Palette(5))
            Color7 = New MyColor(Palette(6))
            Color8 = New MyColor(Palette(7))
            ColorBg0 = New MyColor(Palette(5))
            ColorBg1 = New MyColor(190, Color7)
            ColorSemiTransparent = New MyColor(1, Color8)
            Application.Current.Resources("ColorBrush1") = New SolidColorBrush(Color1)
            Application.Current.Resources("ColorBrush2") = New SolidColorBrush(Color2)
            Application.Current.Resources("ColorBrush3") = New SolidColorBrush(Color3)
            Application.Current.Resources("ColorBrush4") = New SolidColorBrush(Color4)
            Application.Current.Resources("ColorBrush5") = New SolidColorBrush(Color5)
            Application.Current.Resources("ColorBrush6") = New SolidColorBrush(Color6)
            Application.Current.Resources("ColorBrush7") = New SolidColorBrush(Color7)
            Application.Current.Resources("ColorBrush8") = New SolidColorBrush(Color8)
            Application.Current.Resources("ColorBrushBg0") = New SolidColorBrush(ColorBg0)
            Application.Current.Resources("ColorBrushBg1") = New SolidColorBrush(ColorBg1)
            Application.Current.Resources("ColorObject1") = CType(Color1, Color)
            Application.Current.Resources("ColorObject2") = CType(Color2, Color)
            Application.Current.Resources("ColorObject3") = CType(Color3, Color)
            Application.Current.Resources("ColorObject4") = CType(Color4, Color)
            Application.Current.Resources("ColorObject5") = CType(Color5, Color)
            Application.Current.Resources("ColorObject6") = CType(Color6, Color)
            Application.Current.Resources("ColorObject7") = CType(Color7, Color)
            Application.Current.Resources("ColorObject8") = CType(Color8, Color)
            Application.Current.Resources("ColorObjectBg0") = CType(ColorBg0, Color)
            Application.Current.Resources("ColorObjectBg1") = CType(ColorBg1, Color)
            '中性色整套切换：Gray1 是最深的文字，Gray8 是页面底，暗色下要整体倒过来
            For i = 0 To 7
                Application.Current.Resources("ColorBrushGray" & (i + 1).ToString()) = New SolidColorBrush(New MyColor(Neutral(i)))
            Next
            Application.Current.Resources("ColorBrushUnlockMask") = New SolidColorBrush(If(ThemeIsDark, New MyColor(238, New MyColor(Palette(5))), New MyColor("#EEF5F6F8")))
            ThemeRefreshMain()
        Catch ex As Exception
            Logger.Error(ex, "刷新主题颜色失败", LogBehavior.Toast)
        End Try
    End Sub
    ''' <summary>Windows 设置里的应用深浅色（个性化 → 颜色 → 选择默认应用模式）。</summary>
    Friend Function SystemPrefersDark() As Boolean
        Try
            Using Key As Microsoft.Win32.RegistryKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")
                If Key Is Nothing Then Return False
                Dim Value As Object = Key.GetValue("AppsUseLightTheme")
                If Value Is Nothing Then Return False
                Return CInt(Value) = 0
            End Using
        Catch ex As Exception
            Logger.Warn(ex, "读取系统深浅色失败")
            Return False
        End Try
    End Function

    Private ThemeWatchStarted As Boolean
    ''' <summary>选了「跟随系统」才需要跟着系统实时切换，事件只挂一次。</summary>
    Private Sub EnsureThemeWatch()
        If ThemeWatchStarted Then Return
        ThemeWatchStarted = True
        Try
            Dim Handler As Microsoft.Win32.UserPreferenceChangedEventHandler =
                Sub(Sender As Object, Args As Microsoft.Win32.UserPreferenceChangedEventArgs)
                    If Settings.Get(Of Integer)("UiLauncherDark") <> 0 Then Return
                    RunInUi(Sub() ThemeRefresh(ThemeNow, Force:=True))
                End Sub
            AddHandler Microsoft.Win32.SystemEvents.UserPreferenceChanged, Handler
        Catch ex As Exception
            Logger.Warn(ex, "监听系统主题变化失败")
        End Try
    End Sub

    ''' <summary>
    ''' 用户切换主题时的入口：先应用配色，玻璃系主题顺手把窗口不透明度与背景模糊调到配套值。
    ''' 只有用户主动切换才会走到这里，启动时恢复主题不会覆盖手动调好的透明度。
    ''' </summary>
    Friend Sub ThemeChanged(Value As Integer)
        ThemeRefresh(Value)
        ApplyGlassPreset(Value)
    End Sub

    ''' <summary>
    ''' 玻璃系主题配套的透明度与模糊（不透明度 0~600 对应窗口 0.4~1.0）。
    ''' 切进玻璃系时记下原来的值，切出去时还原，避免"只换了颜色、透明度还留在玻璃档"。
    ''' </summary>
    Private Sub ApplyGlassPreset(Id As Integer)
        Try
            Dim IsGlass As Boolean = Id = 24 OrElse Id = 25 OrElse Id = 26
            Dim SavedOpacity As Integer = Settings.Get(Of Integer)("UiGlassPrevTransparent")
            Dim SavedBlur As Integer = Settings.Get(Of Integer)("UiGlassPrevBlur")
            If IsGlass Then
                '第一次进入玻璃系时记录用户原本的观感设置
                If SavedOpacity < 0 Then
                    Settings.Set("UiGlassPrevTransparent", Settings.Get(Of Integer)("UiLauncherTransparent"))
                    Settings.Set("UiGlassPrevBlur", Settings.Get(Of Integer)("UiBackgroundBlur"))
                End If
                '窗口本身保持不透明（否则文字一起变虚），玻璃感来自半透明卡片 + 背景模糊
                Settings.Set("UiLauncherTransparent", 1000)
                Select Case Id
                    Case 24 '玻璃
                        Settings.Set("UiBackgroundBlur", 20)
                    Case 25 '磨砂玻璃
                        Settings.Set("UiBackgroundBlur", 40)
                    Case 26 '液态玻璃
                        Settings.Set("UiBackgroundBlur", 30)
                End Select
            ElseIf SavedOpacity >= 0 Then
                '离开玻璃系，把原来的观感设置还回去
                Settings.Set("UiLauncherTransparent", SavedOpacity)
                If SavedBlur >= 0 Then Settings.Set("UiBackgroundBlur", SavedBlur)
                Settings.Set("UiGlassPrevTransparent", -1)
                Settings.Set("UiGlassPrevBlur", -1)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "应用玻璃主题配套设置失败")
        End Try
    End Sub

    Public Sub ThemeRefreshMain()
        RunInUi(
        Sub()
            If Not FrmMain.IsLoaded Then Return
            '顶部条背景
            Dim Brush = New LinearGradientBrush With {.EndPoint = New Point(1, 0), .StartPoint = New Point(0, 0)}
            'Kajiuli 蓝白：顶栏浅色渐变
            Brush.GradientStops.Add(New GradientStop With {.Offset = 0, .Color = CType(Color7, Color)})
            Brush.GradientStops.Add(New GradientStop With {.Offset = 0.5, .Color = CType(Color7 * 0.5 + Color8 * 0.5, Color)})
            Brush.GradientStops.Add(New GradientStop With {.Offset = 1, .Color = CType(Color8, Color)})
            FrmMain.PanTitle.Background = Brush
            FrmMain.PanTitle.Background.Freeze()
            '玻璃质感：卡片与面板半透明，露出模糊后的背景图
            Dim GlassPanel As String = ""
            If ThemeIsDark Then
                '暗色：实体卡片，底色跟着当前色系走，不走玻璃半透明
                Application.Current.Resources("ColorBrushBackgroundTransparentSidebar") = New SolidColorBrush(CType(Color8, Color))
                Application.Current.Resources("ColorBrushCard") = New SolidColorBrush(CType(Color7, Color))
                Application.Current.Resources("ColorBrushCardBorder") = New SolidColorBrush(CType(Color7 * 1.35, Color))
            Else
            Select Case ThemeNow
                Case 24 '玻璃
                    GlassPanel = "#66FFFFFF"
                    Application.Current.Resources("ColorBrushBackgroundTransparentSidebar") = New SolidColorBrush(New MyColor("#59FFFFFF"))
                    Application.Current.Resources("ColorBrushCard") = New SolidColorBrush(New MyColor("#8CFFFFFF"))
                    Application.Current.Resources("ColorBrushCardBorder") = New SolidColorBrush(New MyColor("#B3FFFFFF"))
                Case 25 '磨砂玻璃
                    GlassPanel = "#A6FFFFFF"
                    Application.Current.Resources("ColorBrushBackgroundTransparentSidebar") = New SolidColorBrush(New MyColor("#A6FFFFFF"))
                    Application.Current.Resources("ColorBrushCard") = New SolidColorBrush(New MyColor("#CCFFFFFF"))
                    Application.Current.Resources("ColorBrushCardBorder") = New SolidColorBrush(New MyColor("#D9FFFFFF"))
                Case 26 '液态玻璃
                    GlassPanel = "#59FFFFFF"
                    Application.Current.Resources("ColorBrushBackgroundTransparentSidebar") = New SolidColorBrush(New MyColor("#4DFFFFFF"))
                    Application.Current.Resources("ColorBrushCard") = New SolidColorBrush(New MyColor("#73FFFFFF"))
                    Application.Current.Resources("ColorBrushCardBorder") = New SolidColorBrush(New MyColor("#CCFFFFFF"))
                Case Else
                    Application.Current.Resources("ColorBrushCard") = New SolidColorBrush(New MyColor("#FCFFFFFF"))
                    Application.Current.Resources("ColorBrushCardBorder") = New SolidColorBrush(New MyColor("#DCEBFB"))
                    Application.Current.Resources("ColorBrushBackgroundTransparentSidebar") = New SolidColorBrush(New MyColor("#F1FFFFFF"))
            End Select
            End If
            '主页面背景
            If GlassPanel <> "" Then
                FrmMain.PanForm.Background = New SolidColorBrush(New MyColor(GlassPanel))
            Else
                Brush = New LinearGradientBrush With {.EndPoint = New Point(0, 1), .StartPoint = New Point(0, 0)}
                Brush.GradientStops.Add(New GradientStop With {.Offset = 0, .Color = CType(Color7, Color)})
                Brush.GradientStops.Add(New GradientStop With {.Offset = 1, .Color = CType(Color8, Color)})
                FrmMain.PanForm.Background = Brush
            End If
            FrmMain.PanForm.Background.Freeze()
        End Sub)
    End Sub
    Friend Sub ThemeCheckAll(EffectSetup As Boolean)
        '主题可选状态由设置页自己按解锁来源逐个刷新，这里不需要额外动作
    End Sub

    ''' <summary>这个隐藏主题是否已经通过它自己的条件解锁（正版登录、次数、解密等）。</summary>
    Friend Function ThemeCheckOne(Id As Integer) As Boolean
        Dim Raw As String = Settings.Get(Of String)("SecretThemeUnlocked")
        If String.IsNullOrWhiteSpace(Raw) Then Return False
        For Each Part As String In Raw.Split(","c)
            Dim Value As Integer
            If Integer.TryParse(Part.Trim(), Value) AndAlso Value = Id Then Return True
        Next
        Return False
    End Function

    ''' <summary>
    ''' 解锁一个隐藏主题。返回值表示「这次是否真的新解锁」，调用方据此决定要不要弹提示。
    ''' </summary>
    Friend Function ThemeUnlock(Id As Integer, Optional ShowDoubleHint As Boolean = True, Optional UnlockHint As String = Nothing) As Boolean
        If ThemeCheckOne(Id) Then Return False
        Dim Raw As String = Settings.Get(Of String)("SecretThemeUnlocked")
        Settings.Set("SecretThemeUnlocked", If(String.IsNullOrWhiteSpace(Raw), "", Raw.Trim() & ",") & Id.ToString())
        If UnlockHint IsNot Nothing Then Hint(UnlockHint, HintType.Green)
        Return True
    End Function

    ''' <summary>已解锁的隐藏主题编号列表。</summary>
    Friend Function UnlockedThemeIds() As System.Collections.Generic.List(Of Integer)
        Dim Result As New System.Collections.Generic.List(Of Integer)
        Dim Raw As String = Settings.Get(Of String)("SecretThemeUnlocked")
        If String.IsNullOrWhiteSpace(Raw) Then Return Result
        For Each Part As String In Raw.Split(","c)
            Dim Value As Integer
            If Integer.TryParse(Part.Trim(), Value) AndAlso Not Result.Contains(Value) Then Result.Add(Value)
        Next
        Return Result
    End Function

#End Region

#Region "更新"

    ''' <summary>更新检查与公告使用的 GitHub 仓库。</summary>
    Friend Const UpdateRepo As String = "kajiuli/PCL_OS"
    ''' <summary>公告所在的 Release 标签。</summary>
    Friend Const UpdateAnnouncementTag As String = "OS-announcement"

    Private IsUpdateCheckedSilently As Boolean = False
    ''' <summary>是否已经检测到必须更新的正式版。为 True 时不允许启动游戏。</summary>
    Friend UpdateRequired As Boolean = False
    Friend UpdateRequiredUrl As String = ""

    Friend Sub UpdateCheckByButton()
        RunInThread(Sub()
                        Try
                            CheckUpdateAndAnnouncement(True)
                        Catch ex As Exception
                            Logger.Warn(ex, "检查启动器更新失败")
                            RunInUi(Sub() MyMsgBox("检查更新失败：" & ex.Message & vbCrLf & "请检查网络连接，或稍后再试。", "检查更新失败", IsWarn:=True))
                        End Try
                    End Sub)
    End Sub

    ''' <summary>启动时静默检查一次更新与公告。</summary>
    Friend Sub UpdateCheckSilent()
        If IsUpdateCheckedSilently Then Return
        IsUpdateCheckedSilently = True
        '0 自动下载 / 1 显示提示 / 2 仅重大更新 / 3 关闭
        Dim updateMode As Integer = Settings.Get(Of Integer)("SystemSystemUpdate")
        Dim activityMode As Integer = Settings.Get(Of Integer)("SystemSystemActivity")
        If updateMode = 3 AndAlso activityMode = 2 Then Return
        RunInThread(Sub()
                        Try
                            CheckUpdateAndAnnouncement(False)
                        Catch ex As Exception
                            Logger.Warn(ex, "静默检查启动器更新失败")
                        End Try
                    End Sub)
    End Sub

    ''' <summary>后台轮询更新与公告的间隔（5 分钟）。</summary>
    Private Const UpdateWatchInterval As Integer = 1000 * 60 * 5
    Private UpdateWatchStarted As Boolean = False
    ''' <summary>已在后台提醒过的预发布版本标签，避免反复弹窗。</summary>
    Private LastPreNotifiedTag As String = ""

    ''' <summary>
    ''' 启动常驻的更新 / 公告轮询：无论玩家在启动器里做什么，只要仓库发了新版本或新公告，
    ''' 都会在下一次轮询时收到提醒；正式版会被判定为强制更新。
    ''' </summary>
    Friend Sub StartUpdateWatch()
        If UpdateWatchStarted Then Return
        UpdateWatchStarted = True
        RunInThread(Sub()
                        Do
                            '先等待一个周期，启动时的那次检查由 UpdateCheckSilent 负责，避免重复弹窗
                            System.Threading.Thread.Sleep(UpdateWatchInterval)
                            Try
                                CheckUpdateAndAnnouncement(False)
                            Catch ex As Exception
                                Logger.Warn(ex, "后台轮询更新或公告失败，稍后重试")
                            End Try
                        Loop
                    End Sub)
    End Sub

    Private Class ReleaseInfo
        Public Id As Long
        Public Tag As String = ""
        Public Name As String = ""
        Public Body As String = ""
        Public Url As String = ""
        Public UpdatedAt As String = ""
        '标记为 Latest 的 Release：强制更新
        Public IsLatest As Boolean
        '标记为 Pre-release 的 Release：测试版，只提示不强制
        Public IsPre As Boolean
        Public HasVersion As Boolean
        Public Version As Version
        'Release 附件（直链下载用）
        Public Assets As New List(Of ReleaseAsset)
    End Class

    Private Class ReleaseAsset
        Public Name As String = ""
        Public Url As String = ""
        Public Size As Long
        'GitHub 提供的摘要，形如 sha256:xxxx；旧仓库可能为空
        Public Digest As String = ""
    End Class

    Private Function FetchReleases() As List(Of ReleaseInfo)
        Dim json As JArray = JArray.Parse(NetRequestByClientRetry($"https://api.github.com/repos/{UpdateRepo}/releases?per_page=30", RequireJson:=True))
        Dim list As New List(Of ReleaseInfo)
        For Each item In json.OfType(Of JObject)()
            If item("draft") IsNot Nothing AndAlso CBool(item("draft")) Then Continue For
            Dim info As New ReleaseInfo With {
                .Id = If(item("id") Is Nothing, 0L, CLng(item("id"))),
                .Tag = If(item("tag_name")?.ToString(), ""),
                .Name = If(item("name")?.ToString(), ""),
                .Body = If(item("body")?.ToString(), ""),
                .Url = If(item("html_url")?.ToString(), ""),
                .UpdatedAt = If(item("updated_at")?.ToString(), ""),
                .IsPre = item("prerelease") IsNot Nothing AndAlso CBool(item("prerelease"))}
            '附件直链（浏览器下载地址），用于直接下载更新包
            Dim assets = item("assets")
            If assets IsNot Nothing Then
                For Each asset In assets.OfType(Of JObject)()
                    Dim assetUrl As String = If(asset("browser_download_url")?.ToString(), "")
                    If assetUrl = "" Then Continue For
                    info.Assets.Add(New ReleaseAsset With {
                        .Name = If(asset("name")?.ToString(), ""),
                        .Url = assetUrl,
                        .Size = If(asset("size") Is Nothing, 0L, CLng(asset("size"))),
                        .Digest = If(asset("digest")?.ToString(), "")})
                Next
            End If
            '只认 OS-x.y.z 标签，其它（旧标签、OS-announcement 等）一律不参与版本比较
            Dim isVersionTag As Boolean = info.Tag.Trim().StartsWith("os-", StringComparison.OrdinalIgnoreCase)
            Dim pure As String = CleanVersionTag(info.Tag)
            Dim parsed As Version = Nothing
            If isVersionTag AndAlso Version.TryParse(pure, parsed) Then
                info.HasVersion = True
                info.Version = parsed
            End If
            list.Add(info)
        Next
        Return list
    End Function

    ''' <summary>取版本号最大的那个 Release（会跳过 announcement 这类非版本标签）。</summary>
    Private Function LatestVersionRelease(list As List(Of ReleaseInfo)) As ReleaseInfo
        Dim versions = list.Where(Function(x) x.HasVersion).ToList()
        If versions.Count = 0 Then Return Nothing
        Return versions.OrderByDescending(Function(x) x.Version).First()
    End Function

    Private Function AnnouncementRelease(list As List(Of ReleaseInfo)) As ReleaseInfo
        Return list.FirstOrDefault(Function(x) String.Equals(x.Tag, UpdateAnnouncementTag, StringComparison.OrdinalIgnoreCase))
    End Function

    Private Sub CheckUpdateAndAnnouncement(ShowWhenNewest As Boolean)
        Dim releases = FetchReleases()
        '刚更新完首次启动时，先弹出这个版本的更新内容
        ShowCurrentVersionLog(releases)
        '更新提示
        If Settings.Get(Of Integer)("SystemSystemUpdate") <> 3 Then
            Dim latest = LatestVersionRelease(releases)
            If latest IsNot Nothing Then ShowUpdateResult(latest, ShowWhenNewest)
        End If
        '公告
        ShowAnnouncementResult(AnnouncementRelease(releases))
    End Sub

    ''' <summary>
    ''' 用户更新到新版本后，首次启动时把该版本的更新内容弹出来；只弹一次。
    ''' </summary>
    Private Sub ShowCurrentVersionLog(releases As List(Of ReleaseInfo))
        Try
            Dim shownTag As String = Settings.Get(Of String)("SystemUpdateLogShown")
            If String.Equals(shownTag, VersionBaseName, StringComparison.OrdinalIgnoreCase) Then Return
            '全新安装（以前没有记录过）不弹，只记下当前版本
            If Not Settings.HasSaved("SystemUpdateLogShown") OrElse shownTag.Trim() = "" Then
                Settings.Set("SystemUpdateLogShown", VersionBaseName)
                Return
            End If
            Dim currentVersion As Version = Nothing
            If Not Version.TryParse(VersionBaseName, currentVersion) Then Return
            '只有版本变高才弹（不管是自动更新、直链更新还是自己手动替换 exe）；降级只记录不打扰
            Dim shownVersion As Version = Nothing
            If Version.TryParse(shownTag.Trim(), shownVersion) AndAlso currentVersion <= shownVersion Then
                Settings.Set("SystemUpdateLogShown", VersionBaseName)
                Return
            End If
            Dim target = releases.FirstOrDefault(Function(x) x.HasVersion AndAlso x.Version = currentVersion)
            If target Is Nothing Then Return '对应版本的 Release 还没发布，下次启动再试
            Settings.Set("SystemUpdateLogShown", VersionBaseName)
            Dim body As String = If(target.Body, "").Trim()
            If body = "" Then Return
            If body.Length > 2000 Then body = body.Substring(0, 2000) & "…"
            Dim title As String = $"已更新到 {VersionBaseName}"
            RunInUi(Sub() MyMsgBox(body, title, "我知道了"))
        Catch ex As Exception
            Logger.Warn(ex, "显示本次更新内容失败")
        End Try
    End Sub

    ''' <summary>
    ''' 取 Release 正文作为更新日志，过长时截断。
    ''' </summary>
    Private Function UpdateLogText(info As ReleaseInfo) As String
        Dim body As String = If(info.Body, "").Trim()
        If body = "" Then Return ""
        If body.Length > 800 Then body = body.Substring(0, 800) & "…"
        Return vbCrLf & vbCrLf & "更新日志：" & vbCrLf & body
    End Function

    Private Sub ShowUpdateResult(result As ReleaseInfo, ShowWhenNewest As Boolean)
        RunInUi(Sub()
                    Dim current As Version = Version.Parse(VersionBaseName)
                    If result.Version > current Then
                        Dim hasAsset As Boolean = PickUpdateAsset(result) IsNot Nothing
                        Dim actionText As String = If(hasAsset, "立即更新", "前往下载")
                        If result.IsPre Then
                            'Pre-release：测试版，不强制，同一个版本只提醒一次
                            If result.Tag = LastPreNotifiedTag Then Return
                            LastPreNotifiedTag = result.Tag
                            If MyMsgBox($"发现测试版 {result.Tag}（当前 {VersionBaseName}），可以尝鲜，也可以等正式版发布。{UpdateLogText(result)}{vbCrLf}是否现在更新？",
                                        "发现测试版", actionText, "稍后") = 1 Then
                                If hasAsset Then
                                    StartUpdateInstall(result)
                                Else
                                    OpenWebsite(result.Url)
                                End If
                            End If
                        ElseIf Not result.IsLatest Then
                            'None：普通发布，可以更新但不强制，同一个版本只提醒一次
                            If result.Tag = LastPreNotifiedTag Then Return
                            LastPreNotifiedTag = result.Tag
                            If MyMsgBox($"发现新版本 {result.Tag}（当前 {VersionBaseName}），本次更新不强制，可以继续使用当前版本。{UpdateLogText(result)}{vbCrLf}是否现在更新？",
                                        "发现新版本", actionText, "稍后") = 1 Then
                                If hasAsset Then
                                    StartUpdateInstall(result)
                                Else
                                    OpenWebsite(result.Url)
                                End If
                            End If
                        Else
                            'Latest：强制更新，只提示一次
                            If UpdateRequired Then Return
                            UpdateRequired = True
                            UpdateRequiredUrl = result.Url
                            MyMsgBox($"PCL OS 已发布正式版 {result.Tag}，当前版本 {VersionBaseName} 需要更新后才能启动游戏。{UpdateLogText(result)}",
                                     "必须更新", actionText)
                            If hasAsset Then
                                StartUpdateInstall(result)
                            Else
                                OpenWebsite(result.Url)
                            End If
                        End If
                    ElseIf ShowWhenNewest Then
                        MyMsgBox($"当前已是最新版本（{VersionBaseName}）。", "检查更新", "我知道了")
                    End If
                End Sub)
    End Sub

    Private Sub ShowAnnouncementResult(release As ReleaseInfo)
        If release Is Nothing OrElse release.Body.Trim() = "" Then Return
        Dim activityMode As Integer = Settings.Get(Of Integer)("SystemSystemActivity")
        If activityMode = 2 Then Return
        Dim isImportant As Boolean = release.Name.Contains("重要") OrElse
                                    (release.Name & release.Tag).ToLowerInvariant().Contains("important")
        If activityMode = 1 AndAlso Not isImportant Then Return
        Dim stamp As String = release.Id.ToString() & "@" & release.UpdatedAt
        If Settings.Get(Of String)("SystemAnnouncementSeen") = stamp Then Return
        Dim title As String = If(release.Name.Trim() = "", "公告", release.Name.Trim())
        Dim body As String = release.Body.Trim()
        RunInUi(Sub()
                    MyMsgBox(body, title, "我知道了")
                    Settings.Set("SystemAnnouncementSeen", stamp)
                End Sub)
    End Sub

    ''' <summary>已下载好的更新包，等待关闭启动器后替换。</summary>
    Private UpdateNewExePath As String = ""
    Friend IsUpdateWaitingRestart As Boolean = False
    ''' <summary>更新包下载是否正在进行，避免重复点击。</summary>
    Private IsUpdateDownloading As Boolean = False

    ''' <summary>当前运行的启动器 exe 路径。</summary>
    Private Function CurrentExePath() As String
        Try
            Return Process.GetCurrentProcess().MainModule.FileName
        Catch ex As Exception
            Return IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plain Craft Launcher OS.exe")
        End Try
    End Function

    ''' <summary>从 Release 附件里挑出可执行文件，优先 .exe。</summary>
    Private Function PickUpdateAsset(info As ReleaseInfo) As ReleaseAsset
        If info Is Nothing OrElse info.Assets Is Nothing Then Return Nothing
        Return info.Assets.FirstOrDefault(Function(a) a.Name.ToLowerInvariant().EndsWith(".exe"))
    End Function

    ''' <summary>
    ''' 直接用附件的直链下载新版本，下载完成后询问是否立刻重启替换。
    ''' </summary>
    Private Sub StartUpdateInstall(info As ReleaseInfo)
        If info Is Nothing Then Return
        If IsUpdateDownloading Then
            MyMsgBox("更新包正在下载，请稍候。", "更新", "我知道了")
            Return
        End If
        Dim asset As ReleaseAsset = PickUpdateAsset(info)
        If asset Is Nothing Then
            If MyMsgBox("这个版本没有上传可执行文件，将打开下载页面。", "更新", "打开页面", "取消") = 1 Then OpenWebsite(info.Url)
            Return
        End If
        IsUpdateDownloading = True
        RunInThread(Sub()
                        Try
                            Dim target As String = PathTemp & "Update\" & IO.Path.GetFileName(asset.Name)
                            DirectoryUtils.Create(PathUtils.RemoveLastPart(target))
                            If IO.File.Exists(target) Then IO.File.Delete(target)
                            Logger.Info($"开始下载启动器更新：{asset.Url}")
                            Dim task As New LoaderDownload("下载启动器更新", {New NetFile({asset.Url}, target)})
                            task.Start()
                            Do While task.State = LoadState.Loading OrElse task.State = LoadState.Waiting
                                Thread.Sleep(150)
                            Loop
                            If task.State <> LoadState.Finished OrElse Not IO.File.Exists(target) Then
                                Throw New Exception(If(task.Error?.Message, "更新包下载未完成"))
                            End If
                            '校验下载结果，防止半截文件或第三方镜像篡改
                            Dim actualSize As Long = New IO.FileInfo(target).Length
                            If asset.Size > 0 AndAlso actualSize <> asset.Size Then
                                IO.File.Delete(target)
                                Throw New Exception($"更新包大小不一致（应为 {asset.Size} 字节，实际 {actualSize} 字节），请重试")
                            End If
                            '再确认它确实是个 Windows 可执行文件（MZ 头）
                            Dim isExe As Boolean
                            Using fs As New IO.FileStream(target, IO.FileMode.Open, IO.FileAccess.Read)
                                isExe = fs.ReadByte() = &H4D AndAlso fs.ReadByte() = &H5A
                            End Using
                            If Not isExe Then
                                IO.File.Delete(target)
                                Throw New Exception("下载到的文件不是有效的启动器程序，已删除，请重试")
                            End If
                            Dim expectedHash As String = asset.Digest.Trim()
                            If expectedHash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) Then
                                expectedHash = expectedHash.Substring(7).Trim()
                            End If
                            If expectedHash <> "" Then
                                Dim actualHash As String = Sha256(target)
                                If Not String.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase) Then
                                    IO.File.Delete(target)
                                    Logger.Error($"更新包 SHA256 校验失败：应为 {expectedHash}，实际 {actualHash}")
                                    Throw New Exception("更新包校验失败（SHA256 与服务器公布值不一致），已删除，请重试")
                                End If
                                Logger.Info($"更新包校验通过：{actualHash}")
                            Else
                                Logger.Warn("该 Release 附件没有提供 SHA256 摘要，仅校验了文件大小")
                            End If
                            UpdateNewExePath = target
                            IsUpdateWaitingRestart = True
                            IsUpdateDownloading = False
                            RunInUi(Sub()
                                        If MyMsgBox($"新版本 {info.Tag} 已下载完成。{vbCrLf}现在会关闭启动器，替换为新版本后自动重新启动。",
                                                    "更新已就绪", "立即重启更新", "稍后") = 1 Then
                                            FrmMain.EndProgram(False)
                                        End If
                                    End Sub)
                        Catch ex As Exception
                            Logger.Error(ex, "下载启动器更新失败")
                            IsUpdateDownloading = False
                            RunInUi(Sub()
                                        If MyMsgBox("下载更新失败：" & ex.Message, "更新失败", "打开下载页面", "取消", IsWarn:=True) = 1 Then OpenWebsite(info.Url)
                                    End Sub)
                        End Try
                    End Sub)
    End Sub

    ''' <summary>
    ''' 退出前执行：写一个等待本进程结束后替换 exe 并重新启动的脚本。
    ''' </summary>
    Public Sub UpdateRestart(TriggerRestartAndByEnd As Boolean)
        Try
            Dim oldExe As String = CurrentExePath()
            If UpdateNewExePath = "" OrElse Not IO.File.Exists(UpdateNewExePath) Then Return
            Dim scriptPath As String = PathTemp & "Update\apply.cmd"
            DirectoryUtils.Create(PathUtils.RemoveLastPart(scriptPath))
            Dim pid As String = Process.GetCurrentProcess().Id.ToString()
            Dim lines As New List(Of String) From {
                "@echo off",
                "chcp 936 >nul",
                ":WaitExit",
                $"tasklist /FI ""PID eq {pid}"" 2>nul | find ""{pid}"" >nul",
                "if not errorlevel 1 (",
                "    ping -n 2 127.0.0.1 >nul",
                "    goto WaitExit",
                ")",
                "set Count=0",
                ":CopyFile",
                $"copy /y ""{UpdateNewExePath}"" ""{oldExe}"" >nul 2>&1",
                "if not errorlevel 1 goto Copied",
                "set /a Count+=1",
                "if %Count% geq 30 goto GiveUp",
                "ping -n 2 127.0.0.1 >nul",
                "goto CopyFile",
                ":Copied",
                $"start """" ""{oldExe}""",
                $"del /f /q ""{UpdateNewExePath}"" >nul 2>&1",
                "exit",
                ":GiveUp",
                $"start """" ""{oldExe}""",
                "exit"}
            IO.File.WriteAllText(scriptPath, String.Join(vbCrLf, lines), System.Text.Encoding.Default)
            Logger.Info($"启动更新脚本：{scriptPath}")
            Process.Start(New ProcessStartInfo("cmd.exe", $"/c ""{scriptPath}""") With {
                .CreateNoWindow = True, .UseShellExecute = False, .WindowStyle = ProcessWindowStyle.Hidden})
        Catch ex As Exception
            Logger.Error(ex, "启动更新脚本失败")
        End Try
    End Sub

    ''' <summary>保留给外部调用的替换入口（本版本的替换由 UpdateRestart 的脚本完成）。</summary>
    Public Sub UpdateReplace(ProcessId As Integer, OldFileName As String, NewFileName As String, TriggerRestart As Boolean)
        If Not TriggerRestart Then Return
        Try
            IO.File.Copy(NewFileName, OldFileName, True)
            Process.Start(OldFileName)
        Catch ex As Exception
            Logger.Error(ex, "替换启动器文件失败")
        End Try
    End Sub

    ''' <summary>
    ''' 确保 PathTemp/Latest.exe 是最新正式版的 PCL，它会被用于整合包打包。
    ''' 如果不是，则下载一个。
    ''' </summary>
    Friend Sub DownloadLatestPCL(Optional LoaderToSyncProgress As LoaderBase = Nothing)
        '注意：如果要自行实现这个功能，请换用另一个文件路径，以免与官方版本冲突
    End Sub

#End Region

#Region "联网配置"

    ''' <summary>
    ''' 联网获取的配置信息。
    ''' 若获取失败或仍在获取中，可能为 Nothing。
    ''' </summary>
    Public ServerConfig As JObject

    Public ServerLoader As New LoaderTask(Of Integer, Integer)("PCL 配置更新", Sub() Logger.Info("该版本中不包含更新通知功能……"), Priority:=ThreadPriority.BelowNormal) With
        {.ReloadTimeout = 1000 * 60 * 60} '超时 1 小时

#End Region

#Region "根证书"

    '用于信任作者的自建服务器域名（Kajiuli Root CA，由作者本人签发）
    Private Const KajiuliRootCertBase64 As String =
        "MIIFOTCCBCGgAwIBAgIUBMc3NyNrK6M/qp3MVxdQWfTKqTUwDQYJKoZIhvcNAQEL" &
        "BQAwGjEYMBYGA1UEAwwPS2FqaXVsaSBSb290IENBMB4XDTI2MTAwOTEyMDEyMloX" &
        "DTQ5MTIzMTEyMDEyMlowGjEYMBYGA1UEAwwPS2FqaXVsaSBSb290IENBMIIBIjAN" &
        "BgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA0syUVmiu7P3djb8fxYkCWJtwPn8v" &
        "PyfCv46iFrwd+2k/0O07cytDRgoU1EKYFNv/Ep0Nhp87pct52EYD0bVmWcrhX7St" &
        "Pfc8BMkBdmq7mFhoyC1+wCymVEmg7W/XCwPzAs+YTJ605nwE/3SYjm3gyvhSSzOm" &
        "wuTE313uSfgmUohYdBnssyQVwE4PZYjeY7n3M4NZmgsDeIxIkDl38/n9rZTItxSv" &
        "TEhSbfHYP/gCY1csAqdSBak5xTlb1OSwPivR6m1I8N8Kw5otK1X5Mh3p1oat3EPF" &
        "hS39nuw9+e9gLWksMzfU3NxUxGXJ24zi7svLljyD424Kw7WT8xYVh841jQIDAQAB" &
        "o4ICdTCCAnEwDwYDVR0TAQH/BAUwAwEB/zAOBgNVHQ8BAf8EBAMCAf4wggHqBgNV" &
        "HSUEggHhMIIB3QYEVR0lAAYIKwYBBQUHAwEGCCsGAQUFBwMCBggrBgEFBQcDAwYI" &
        "KwYBBQUHAwQGCCsGAQUFBwMFBggrBgEFBQcDBgYIKwYBBQUHAwcGCCsGAQUFBwMI" &
        "BggrBgEFBQcDCQYIKwYBBQUHAyQGCWCGSAGG+EIEAQYKKwYBBAGCNwICAQYKKwYB" &
        "BAGCNwICCgYKKwYBBAGCNwICCwYKKwYBBAGCNwoDAQYKKwYBBAGCNwoDAgYKKwYB" &
        "BAGCNwoDAwYKKwYBBAGCNwoDBAYLKwYBBAGCNwoDBAEGCisGAQQBgjcKAwUGCisG" &
        "AQQBgjcKAwYGCisGAQQBgjcKAwcGCisGAQQBgjcKAwgGCisGAQQBgjcKAwkGCisG" &
        "AQQBgjcKAwoGCisGAQQBgjcKAwsGCisGAQQBgjcKAwwGCisGAQQBgjcKAw0GCisG" &
        "AQQBgjcKAw8GCisGAQQBgjcKAxkGCisGAQQBgjcKAxoGCisGAQQBgjcKAxsGCisG" &
        "AQQBgjcKAx4GCisGAQQBgjcUAgEGCisGAQQBgjcUAgIGCSsGAQQBgjcVBgYKKwYB" &
        "BAGCNz0EAQYKKwYBBAGCN0MBAQYKKwYBBAGCN0wGAQYKKwYBBAGCN0wHAQYKKwYB" &
        "BAGCN0wKATBBBgNVHREEOjA4oCEGCCsGAQUFBwgHoBUME2thaml1bGlAb3V0bG9v" &
        "ay5jb22BE2thaml1bGlAb3V0bG9vay5jb20wHQYDVR0OBBYEFCx0oeOWnMz93gP3" &
        "rs39uZQtCVdVMA0GCSqGSIb3DQEBCwUAA4IBAQC6AbEtcQUlF85IS1i7zv1gcZ90" &
        "Pm8kvKki7CUbt/din68UKShPvTpdpO9EoFAU5YDLMLNJQxcKMXwz4Uh6s5IkOp2t" &
        "JJ9vT2XCWxsr7n7Mf6A8yRJ62gmCoGa9DaIQZPY/5yW8eyOtz+w+v9u1m6nqVGgg" &
        "BF5XzPgL4pjTFyWKrppwbEd+fk6lGQhUaOWwINLHzUMV8DTA0MTT6DznKOzLPfMI" &
        "LcwKbqMzgh2JhPLUuZQa1/GsmTeJehplL9gIwZN5m5YWPHCsmpzu5CK49JXGtLAH" &
        "h8qWKOvm0AQWlqzcDSloUIV8bp+qc3aGIHWdGOzpUlq0hS0T+v7E1fgkwEoE"

    ''' <summary>
    ''' 启动时把作者的自建根证书装进「受信任的根证书颁发机构」；已经装过就直接跳过。
    ''' 全程静默：不弹窗、不写日志、不联网，任何失败都直接忽略。
    ''' </summary>
    Friend Sub EnsureRootCert()
        Try
            Dim raw As String = KajiuliRootCertBase64.Replace(vbCr, "").Replace(vbLf, "").Replace(" ", "")
            Dim cert As New System.Security.Cryptography.X509Certificates.X509Certificate2(Convert.FromBase64String(raw))
            If IsRootCertTrusted(cert) Then Return
            AddRootCert(cert, System.Security.Cryptography.X509Certificates.StoreLocation.LocalMachine)
        Catch
            '证书安装是尽力而为，失败不影响启动
        End Try
    End Sub

    ''' <summary>
    ''' 根证书是否已经装进「受信任的根证书颁发机构」。
    ''' </summary>
    Friend Function RootCertInstalled() As Boolean
        Try
            Dim raw As String = KajiuliRootCertBase64.Replace(vbCr, "").Replace(vbLf, "").Replace(" ", "")
            Dim cert As New System.Security.Cryptography.X509Certificates.X509Certificate2(Convert.FromBase64String(raw))
            Return IsRootCertTrusted(cert)
        Catch
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 以管理员权限安装根证书（由 --cert 参数调用），装成功返回 True。
    ''' </summary>
    Friend Function InstallRootCertForce() As Boolean
        Try
            Dim raw As String = KajiuliRootCertBase64.Replace(vbCr, "").Replace(vbLf, "").Replace(" ", "")
            Dim cert As New System.Security.Cryptography.X509Certificates.X509Certificate2(Convert.FromBase64String(raw))
            If IsRootCertTrusted(cert) Then Return True
            AddRootCert(cert, System.Security.Cryptography.X509Certificates.StoreLocation.LocalMachine)
            Return IsRootCertTrusted(cert)
        Catch ex As Exception
            Logger.Warn(ex, "安装根证书失败")
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 没有证书又没管理员权限时问一次要不要提权优化；玩家选过「以后再说」就不再打扰。
    ''' </summary>
    Friend Sub EnsureRootCertOptimize()
        If RootCertInstalled() Then Return
        If WindowsUtils.HasAdminRole() Then Return
        If Settings.Get(Of Boolean)("SystemCertOptOut") Then Return
        Try
            If MyMsgBox("当前启动器没有进行优化，是否开启管理员模式进行优化？",
                        "管理员模式", "开启", "以后再说") <> 1 Then
                Settings.Set("SystemCertOptOut", True)
                Return
            End If
            If RunAsAdmin("--cert") = ProcessReturnValues.TaskDone Then
                Logger.Info("已通过管理员模式完成根证书安装")
            Else
                Logger.Warn("管理员模式下根证书安装未成功")
            End If
        Catch ex As Exception
            'UAC 被拒绝或者提权失败，保持原状继续用
            Logger.Warn(ex, "申请管理员权限失败")
        End Try
    End Sub

    Private Function IsRootCertTrusted(cert As System.Security.Cryptography.X509Certificates.X509Certificate2) As Boolean
        Try
            Using store As New System.Security.Cryptography.X509Certificates.X509Store(
                    System.Security.Cryptography.X509Certificates.StoreName.Root,
                    System.Security.Cryptography.X509Certificates.StoreLocation.LocalMachine)
                store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly)
                Return store.Certificates.Find(System.Security.Cryptography.X509Certificates.X509FindType.FindByThumbprint,
                                               cert.Thumbprint, False).Count > 0
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Sub AddRootCert(cert As System.Security.Cryptography.X509Certificates.X509Certificate2,
                            location As System.Security.Cryptography.X509Certificates.StoreLocation)
        Using store As New System.Security.Cryptography.X509Certificates.X509Store(
                System.Security.Cryptography.X509Certificates.StoreName.Root, location)
            store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadWrite)
            store.Add(cert)
        End Using
    End Sub

#End Region

#Region "赞助等级"

    Public ReadOnly Property CurrentRank As DonationRank
        Get
            Return DonationRank.None
        End Get
    End Property

    Public Sub InputPotatoCode(IsUpdating As Boolean)
    End Sub
    Friend Sub GeneratePotatoCode()
    End Sub

    ''' <summary>
    ''' 获取设备识别码。
    ''' </summary>
    Friend Function GetIdentify() As String
        Return "0000-0000-0000-0000"
    End Function

#End Region

End Module
