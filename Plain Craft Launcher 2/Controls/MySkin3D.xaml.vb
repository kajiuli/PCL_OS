Imports System.Windows.Media.Media3D

''' <summary>
''' 以 3D 方式渲染玩家皮肤（含帽子 / 外套 / 袖子 / 裤子叠加层），播放走路动画，并支持鼠标拖动转视角。
''' </summary>
Public Class MySkin3D

    '模型尺寸以皮肤像素为单位，整体高 32 像素
    Private Const PivotY As Double = 16 '整体旋转的支点高度
    Private Const Bulge As Double = 0.5 '叠加层外扩量，做出双层皮肤的厚度
    Private Const TexScale As Integer = 4 '贴图放大倍数，减轻 3D 线性过滤带来的模糊

    Private _Loader As LoaderTask(Of (String, String), String)
    Private SkinBitmap As MyBitmap
    Private RootGroup As New Model3DGroup
    Private YawGroup As New Model3DGroup
    Private BodyGroup As New Model3DGroup
    Private R_ArmGroup As New Model3DGroup
    Private L_ArmGroup As New Model3DGroup
    Private R_LegGroup As New Model3DGroup
    Private L_LegGroup As New Model3DGroup
    Private R_ArmRotation As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private L_ArmRotation As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private R_LegRotation As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private L_LegRotation As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private YawRotation As New AxisAngleRotation3D(New Vector3D(0, 1, 0), -24)
    Private PitchRotation As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)

    Private Phase As Double = -Math.PI / 2
    Private LastTick As Integer = 0
    Private IsWalking As Boolean = False

    Public Sub New()
        InitializeComponent()
        '光照
        Dim Lights As New Model3DGroup
        Lights.Children.Add(New AmbientLight(Color.FromRgb(&HB8, &HB8, &HC0)))
        Lights.Children.Add(New DirectionalLight(Color.FromRgb(&H60, &H60, &H60), New Vector3D(-0.35, -0.6, -1)))
        RootGroup.Children.Add(Lights)
        '四肢的旋转支点
        Dim RArmTransform As New Transform3DGroup
        RArmTransform.Children.Add(New RotateTransform3D(R_ArmRotation, 0, 24, 0))
        R_ArmGroup.Transform = RArmTransform
        Dim LArmTransform As New Transform3DGroup
        LArmTransform.Children.Add(New RotateTransform3D(L_ArmRotation, 0, 24, 0))
        L_ArmGroup.Transform = LArmTransform
        Dim RLegTransform As New Transform3DGroup
        RLegTransform.Children.Add(New RotateTransform3D(R_LegRotation, 0, 12, 0))
        R_LegGroup.Transform = RLegTransform
        Dim LLegTransform As New Transform3DGroup
        LLegTransform.Children.Add(New RotateTransform3D(L_LegRotation, 0, 12, 0))
        L_LegGroup.Transform = LLegTransform
        YawGroup.Children.Add(BodyGroup)
        YawGroup.Children.Add(R_ArmGroup)
        YawGroup.Children.Add(L_ArmGroup)
        YawGroup.Children.Add(R_LegGroup)
        YawGroup.Children.Add(L_LegGroup)
        '整体的左右 / 上下转视角
        Dim WholeTransform As New Transform3DGroup
        WholeTransform.Children.Add(New RotateTransform3D(PitchRotation, 0, PivotY, 0))
        WholeTransform.Children.Add(New RotateTransform3D(YawRotation, 0, PivotY, 0))
        YawGroup.Transform = WholeTransform
        RootGroup.Children.Add(YawGroup)
        Dim Model As New ModelVisual3D With {.Content = RootGroup}
        View.Children.Add(Model)
        '相机
        View.Camera = New PerspectiveCamera With {
            .FieldOfView = 32,
            .Position = New Point3D(0, PivotY, 50),
            .LookDirection = New Vector3D(0, 0, -50),
            .UpDirection = New Vector3D(0, 1, 0),
            .NearPlaneDistance = 5,
            .FarPlaneDistance = 400
        }
        AddHandler CompositionTarget.Rendering, AddressOf OnRendering
    End Sub

    ''' <summary>
    ''' 皮肤加载器。切换登录方式时重新指定。
    ''' </summary>
    Public Sub SetLoader(Source As LoaderTask(Of (String, String), String))
        If Source Is Nothing Then Return
        If Source Is _Loader Then Return
        _Loader = Source
        AddHandler _Loader.OnStateChangedThread, AddressOf LoaderStateChanged
        If _Loader.State = LoadState.Finished Then RunInUi(Sub() Load())
    End Sub

    Private Sub LoaderStateChanged(Target As LoaderBase, NewState As LoadState, OldState As LoadState)
        If NewState = LoadState.Finished Then RunInUi(Sub() Load())
    End Sub

    ''' <summary>
    ''' 直接从图片地址载入皮肤。
    ''' </summary>
    Public Sub LoadFromAddress(Address As String)
        Try
            If String.IsNullOrWhiteSpace(Address) Then Return
            SkinBitmap = New MyBitmap(Address)
            Build()
        Catch ex As Exception
            Logger.Warn(ex, "3D 皮肤载入失败")
        End Try
    End Sub

    ''' <summary>
    ''' 按当前加载器的输出建模。loader 完成或页面刷新显示时调用。
    ''' </summary>
    Public Sub Load()
        If _Loader Is Nothing Then Return
        If _Loader.State <> LoadState.Finished Then Return
        LoadFromAddress(_Loader.Output)
    End Sub

#Region "拖动视角"

    Private IsDragging As Boolean = False
    Private DragStart As Point
    Private DragYaw As Double = -24
    Private DragPitch As Double = 0

    Private Sub PanBack_MouseLeftButtonDown(sender As Object, e As MouseButtonEventArgs) Handles Me.MouseLeftButtonDown
        IsDragging = True
        DragStart = e.GetPosition(Me)
        DragYaw = YawRotation.Angle
        DragPitch = PitchRotation.Angle
        CaptureMouse()
        e.Handled = True
    End Sub

    Private Sub PanBack_MouseMove(sender As Object, e As MouseEventArgs) Handles Me.MouseMove
        If Not IsDragging Then Return
        Dim NowPos As Point = e.GetPosition(Me)
        YawRotation.Angle = DragYaw + (NowPos.X - DragStart.X) * 0.7
        PitchRotation.Angle = Math.Max(-35, Math.Min(35, DragPitch + (NowPos.Y - DragStart.Y) * 0.35))
    End Sub

    Private Sub PanBack_MouseLeftButtonUp(sender As Object, e As MouseButtonEventArgs) Handles Me.MouseLeftButtonUp
        If Not IsDragging Then Return
        IsDragging = False
        ReleaseMouseCapture()
        e.Handled = True
    End Sub

#End Region

#Region "建模"

    ''' <summary>清空模型并隐藏（退出登录时用），避免残留上一个账号的皮肤。</summary>
    Public Sub Clear()
        IsWalking = False
        SkinBitmap = Nothing
        BodyGroup.Children.Clear()
        Visibility = Visibility.Collapsed
    End Sub

    ''' <summary>
    ''' 档位变化后重新判断要不要显示：模拟档位切换、赞助解锁状态变化时调用。
    ''' </summary>
    Public Sub RefreshPlanGate()
        If SkinBitmap Is Nothing OrElse SkinBitmap.Pic Is Nothing Then Return
        If Not ModAfdian.PlanAtLeastMilkTea Then
            BodyGroup.Children.Clear()
            Visibility = Visibility.Collapsed
            Return
        End If
        Visibility = Visibility.Visible
        Build()
    End Sub

    ''' <summary>开发者排查用：把控件当前拿到的皮肤原图存到桌面。</summary>
    Public Sub ExportSkin()
        Try
            If SkinBitmap Is Nothing OrElse SkinBitmap.Pic Is Nothing Then
                Hint("还没加载皮肤", HintType.Red)
                Return
            End If
            Dim SavePath As String = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "PCL皮肤原图.png")
            SkinBitmap.Save(SavePath)
            Hint("已导出皮肤原图：" & SavePath, HintType.Green)
        Catch ex As Exception
            Hint("导出皮肤失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    ''' <summary>
    ''' 重新建模。以皮肤像素为 1 单位，整体高 32 单位。
    ''' </summary>
    Private Sub Build()
        If SkinBitmap Is Nothing OrElse SkinBitmap.Pic Is Nothing Then Return
        '3D 模型只对奶茶档及以上（含开发者身份）开放
        If Not ModAfdian.PlanAtLeastMilkTea Then
            Visibility = Visibility.Collapsed
            Return
        End If
        BodyGroup.Children.Clear()
        R_ArmGroup.Children.Clear()
        L_ArmGroup.Children.Clear()
        R_LegGroup.Children.Clear()
        L_LegGroup.Children.Clear()

        '统一到 64x64，皮肤文件可能是放大过的
        Dim Normal As System.Drawing.Bitmap = NormalizeSkin(SkinBitmap.Pic)
        '第二层（帽子 / 外套 / 袖子 / 裤子）：不透明处用叠加层，透明处填基础层颜色，
        '这样既保留双层厚度，又不会因为 3D 不支持逐像素透明而画出黑块
        Dim Outer As System.Drawing.Bitmap = BuildOuterLayer(Normal)

        '半透明叠加层（刘海、阴影）先按 alpha 混进基础层，眼睛之类才不会被盖掉
        Dim Baked As System.Drawing.Bitmap = NormalizeSkin(SkinBitmap.Pic)
        BakeAll(Baked, Normal)
        '头部第二层（头发/面纱）整层混进头部贴图：不透明处盖住、透明处保留原脸
        BakeHead(Baked, Normal)
        Dim BaseSource As BitmapSource = ToSource(Baked)
        Dim OuterSource As BitmapSource = ToSource(Outer)
        Dim IsSlim As Boolean = IsSlimSkin(Normal)

        '区域顺序：前、后、左、右、顶、底
        '头（叠加层在原图右侧 +32 处）
        AddPart(BodyGroup, 8, 8, 8, 0, 24, 0, 32, 0, BaseSource, OuterSource, Normal,
                Face(8, 8, 8, 8), Face(24, 8, 8, 8), Face(0, 8, 8, 8), Face(16, 8, 8, 8),
                Face(8, 0, 8, 8), Face(16, 0, 8, 8), NoShell:=True)
        '身体
        AddPart(BodyGroup, 8, 12, 4, 0, 12, 0, 0, 16, BaseSource, OuterSource, Normal,
                Face(20, 20, 8, 12), Face(32, 20, 8, 12), Face(16, 20, 4, 12), Face(28, 20, 4, 12),
                Face(20, 16, 8, 4), Face(28, 16, 8, 4))

        '右臂（画面左侧）
        Dim ArmW As Double = If(IsSlim, 3, 4)
        Dim ArmCX As Double = -(4 + ArmW / 2)
        If IsSlim Then
            AddPart(R_ArmGroup, 3, 12, 4, ArmCX, 12, 0, 0, 16, BaseSource, OuterSource, Normal,
                    Face(44, 20, 3, 12), Face(51, 20, 3, 12), Face(40, 20, 4, 12), Face(47, 20, 4, 12),
                    Face(44, 16, 3, 4), Face(47, 16, 3, 4))
        Else
            AddPart(R_ArmGroup, 4, 12, 4, ArmCX, 12, 0, 0, 16, BaseSource, OuterSource, Normal,
                    Face(44, 20, 4, 12), Face(52, 20, 4, 12), Face(40, 20, 4, 12), Face(48, 20, 4, 12),
                    Face(44, 16, 4, 4), Face(48, 16, 4, 4))
        End If

        '左臂
        If IsSlim Then
            AddPart(L_ArmGroup, 3, 12, 4, 4 + ArmW / 2, 12, 0, 16, 0, BaseSource, OuterSource, Normal,
                    Face(36, 52, 3, 12), Face(43, 52, 3, 12), Face(32, 52, 4, 12), Face(39, 52, 4, 12),
                    Face(36, 48, 3, 4), Face(39, 48, 3, 4))
        Else
            AddPart(L_ArmGroup, 4, 12, 4, 6, 12, 0, 16, 0, BaseSource, OuterSource, Normal,
                    Face(36, 52, 4, 12), Face(44, 52, 4, 12), Face(32, 52, 4, 12), Face(40, 52, 4, 12),
                    Face(36, 48, 4, 4), Face(40, 48, 4, 4))
        End If

        '右腿
        AddPart(R_LegGroup, 4, 12, 4, -2, 0, 0, 0, 16, BaseSource, OuterSource, Normal,
                Face(4, 20, 4, 12), Face(12, 20, 4, 12), Face(0, 20, 4, 12), Face(8, 20, 4, 12),
                Face(4, 16, 4, 4), Face(8, 16, 4, 4))
        '左腿
        AddPart(L_LegGroup, 4, 12, 4, 2, 0, 0, -16, 0, BaseSource, OuterSource, Normal,
                Face(20, 52, 4, 12), Face(28, 52, 4, 12), Face(16, 52, 4, 12), Face(24, 52, 4, 12),
                Face(20, 48, 4, 4), Face(24, 48, 4, 4))

        IsWalking = True
        '只有真的拿到皮肤（也就是登录/选了账号）之后才显示模型
        Visibility = Visibility.Visible
    End Sub

    ''' <summary>
    ''' 添加一个部位：先铺基础层，有叠加层时再套一层稍微外扩的外壳。
    ''' </summary>
    Private Sub AddPart(Target As Model3DGroup, W As Double, H As Double, D As Double,
                        CX As Double, BottomY As Double, CZ As Double, OX As Integer, OY As Integer,
                        BaseSource As BitmapSource, OuterSource As BitmapSource, CheckBmp As System.Drawing.Bitmap,
                        Front As Int32Rect, Back As Int32Rect, LeftFace As Int32Rect, RightFace As Int32Rect,
                        Top As Int32Rect, Bottom As Int32Rect, Optional NoShell As Boolean = False)
        AddBox(Target, BaseSource, W, H, D, CX, BottomY, CZ, Front, Back, LeftFace, RightFace, Top, Bottom)
        '头这类脸部细节密集的部位不再叠加几何外壳，第二层直接烘焙进贴图，
        '否则外壳四边形很容易盖住只有一两像素宽的眼睛
        If NoShell Then Return
        If Not AnyOpaque(CheckBmp, OX, OY, Front, Back, LeftFace, RightFace, Top, Bottom) Then Return
        If AllOpaque(CheckBmp, OX, OY, Front, Back, LeftFace, RightFace, Top, Bottom) Then
            '叠加层整块都有内容（外套、裤子）：直接套一个外壳，看得见厚度
            AddBox(Target, OuterSource, W + Bulge, H + Bulge, D + Bulge, CX, BottomY - Bulge / 2, CZ,
                   Offset(Front, OX, OY), Offset(Back, OX, OY), Offset(LeftFace, OX, OY), Offset(RightFace, OX, OY),
                   Offset(Top, OX, OY), Offset(Bottom, OX, OY))
            Return
        End If
        '叠加层有透明处（头发、刘海、衣服破洞）：逐像素镂空，只画有像素的地方
        Dim B As Double = Bulge
        Dim W2 As Double = W + B, H2 As Double = H + B, D2 As Double = D + B
        Dim X0 As Double = CX - W2 / 2, X1 As Double = CX + W2 / 2
        Dim Y0 As Double = BottomY - B / 2, Y1 As Double = Y0 + H2
        Dim Z0 As Double = CZ - D2 / 2, Z1 As Double = CZ + D2 / 2
        AddShellFace(Target, OuterSource, CheckBmp, Front, OX, OY,
                     New Point3D(X0, Y0, Z1), New Point3D(X1, Y0, Z1), New Point3D(X1, Y1, Z1), New Point3D(X0, Y1, Z1))
        AddShellFace(Target, OuterSource, CheckBmp, Back, OX, OY,
                     New Point3D(X1, Y0, Z0), New Point3D(X0, Y0, Z0), New Point3D(X0, Y1, Z0), New Point3D(X1, Y1, Z0))
        AddShellFace(Target, OuterSource, CheckBmp, RightFace, OX, OY,
                     New Point3D(X1, Y0, Z1), New Point3D(X1, Y0, Z0), New Point3D(X1, Y1, Z0), New Point3D(X1, Y1, Z1))
        AddShellFace(Target, OuterSource, CheckBmp, LeftFace, OX, OY,
                     New Point3D(X0, Y0, Z0), New Point3D(X0, Y0, Z1), New Point3D(X0, Y1, Z1), New Point3D(X0, Y1, Z0))
        AddShellFace(Target, OuterSource, CheckBmp, Top, OX, OY,
                     New Point3D(X0, Y1, Z1), New Point3D(X1, Y1, Z1), New Point3D(X1, Y1, Z0), New Point3D(X0, Y1, Z0))
        AddShellFace(Target, OuterSource, CheckBmp, Bottom, OX, OY,
                     New Point3D(X0, Y0, Z0), New Point3D(X1, Y0, Z0), New Point3D(X1, Y0, Z1), New Point3D(X0, Y0, Z1))
    End Sub

    Private Function Offset(Area As Int32Rect, OX As Integer, OY As Integer) As Int32Rect
        Return New Int32Rect(Area.X + OX, Area.Y + OY, Area.Width, Area.Height)
    End Function

    ''' <summary>
    ''' 检查这一组叠加层区域里是否真的有可见像素。
    ''' </summary>
    Private Function AnyOpaque(Bmp As System.Drawing.Bitmap, OX As Integer, OY As Integer, ParamArray Rects As Int32Rect()) As Boolean
        For Each Area As Int32Rect In Rects
            For y As Integer = 0 To Area.Height - 1
                For x As Integer = 0 To Area.Width - 1
                    Dim SX As Integer = Area.X + OX + x, SY As Integer = Area.Y + OY + y
                    If SX < 0 OrElse SY < 0 OrElse SX >= Bmp.Width OrElse SY >= Bmp.Height Then Continue For
                    If Bmp.GetPixel(SX, SY).A >= 200 Then Return True
                Next
            Next
        Next
        Return False
    End Function

    ''' <summary>
    ''' 检查这一组叠加层区域是否每个像素都有内容（外套、裤子这类整块不透明的）。
    ''' </summary>
    Private Function AllOpaque(Bmp As System.Drawing.Bitmap, OX As Integer, OY As Integer, ParamArray Rects As Int32Rect()) As Boolean
        For Each Area As Int32Rect In Rects
            For y As Integer = 0 To Area.Height - 1
                For x As Integer = 0 To Area.Width - 1
                    Dim SX As Integer = Area.X + OX + x, SY As Integer = Area.Y + OY + y
                    If SX < 0 OrElse SY < 0 OrElse SX >= Bmp.Width OrElse SY >= Bmp.Height Then Return False
                    If Bmp.GetPixel(SX, SY).A < 200 Then Return False
                Next
            Next
        Next
        Return True
    End Function

    ''' <summary>
    ''' 生成第二层贴图：叠加层不透明处照搬，透明处填基础层颜色。
    ''' </summary>
    Private Function BuildOuterLayer(Normal As System.Drawing.Bitmap) As System.Drawing.Bitmap
        Dim Layer As New System.Drawing.Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppArgb)
        Using g As System.Drawing.Graphics = System.Drawing.Graphics.FromImage(Layer)
            g.DrawImageUnscaled(Normal, 0, 0)
        End Using
        '头（叠加层在 x+32）
        PunchLayer(Layer, Normal, 32, 0, 8, 8, 8, 8)
        PunchLayer(Layer, Normal, 32, 0, 24, 8, 8, 8)
        PunchLayer(Layer, Normal, 32, 0, 0, 8, 8, 8)
        PunchLayer(Layer, Normal, 32, 0, 16, 8, 8, 8)
        PunchLayer(Layer, Normal, 32, 0, 8, 0, 8, 8)
        PunchLayer(Layer, Normal, 32, 0, 16, 0, 8, 8)
        '身体（y+16）
        PunchLayer(Layer, Normal, 0, 16, 20, 20, 8, 12)
        PunchLayer(Layer, Normal, 0, 16, 32, 20, 8, 12)
        PunchLayer(Layer, Normal, 0, 16, 16, 20, 4, 12)
        PunchLayer(Layer, Normal, 0, 16, 28, 20, 4, 12)
        PunchLayer(Layer, Normal, 0, 16, 20, 16, 8, 4)
        PunchLayer(Layer, Normal, 0, 16, 28, 16, 8, 4)
        '右臂（y+16）
        PunchLayer(Layer, Normal, 0, 16, 44, 20, 4, 12)
        PunchLayer(Layer, Normal, 0, 16, 52, 20, 4, 12)
        PunchLayer(Layer, Normal, 0, 16, 40, 20, 4, 12)
        PunchLayer(Layer, Normal, 0, 16, 48, 20, 4, 12)
        PunchLayer(Layer, Normal, 0, 16, 44, 16, 4, 4)
        PunchLayer(Layer, Normal, 0, 16, 48, 16, 4, 4)
        '右腿（y+16）
        PunchLayer(Layer, Normal, 0, 16, 4, 20, 4, 12)
        PunchLayer(Layer, Normal, 0, 16, 12, 20, 4, 12)
        PunchLayer(Layer, Normal, 0, 16, 0, 20, 4, 12)
        PunchLayer(Layer, Normal, 0, 16, 8, 20, 4, 12)
        PunchLayer(Layer, Normal, 0, 16, 4, 16, 4, 4)
        PunchLayer(Layer, Normal, 0, 16, 8, 16, 4, 4)
        '左臂（x+16）
        PunchLayer(Layer, Normal, 16, 0, 36, 52, 4, 12)
        PunchLayer(Layer, Normal, 16, 0, 44, 52, 4, 12)
        PunchLayer(Layer, Normal, 16, 0, 32, 52, 4, 12)
        PunchLayer(Layer, Normal, 16, 0, 40, 52, 4, 12)
        PunchLayer(Layer, Normal, 16, 0, 36, 48, 4, 4)
        PunchLayer(Layer, Normal, 16, 0, 40, 48, 4, 4)
        '左腿（x-16）
        PunchLayer(Layer, Normal, -16, 0, 20, 52, 4, 12)
        PunchLayer(Layer, Normal, -16, 0, 28, 52, 4, 12)
        PunchLayer(Layer, Normal, -16, 0, 16, 52, 4, 12)
        PunchLayer(Layer, Normal, -16, 0, 24, 52, 4, 12)
        PunchLayer(Layer, Normal, -16, 0, 20, 48, 4, 4)
        PunchLayer(Layer, Normal, -16, 0, 24, 48, 4, 4)
        Return Layer
    End Function

    ''' <summary>
    ''' 把 (BX,BY) 处的叠加层像素写到 (BX+OX, BY+OY)，不透明才照搬，否则填基础层颜色。
    ''' </summary>
    Private Sub PunchLayer(Layer As System.Drawing.Bitmap, Normal As System.Drawing.Bitmap,
                           OX As Integer, OY As Integer, BX As Integer, BY As Integer, W As Integer, H As Integer)
        For y As Integer = 0 To H - 1
            For x As Integer = 0 To W - 1
                Dim DX As Integer = BX + OX + x, DY As Integer = BY + OY + y
                If DX < 0 OrElse DY < 0 OrElse DX >= Layer.Width OrElse DY >= Layer.Height Then Continue For
                Dim Top As System.Drawing.Color = Normal.GetPixel(DX, DY)
                Dim Bottom As System.Drawing.Color = Normal.GetPixel(BX + x, BY + y)
                If Top.A = 0 Then
                    '完全透明：直接填基础层颜色，外壳上这块就看不见
                    Layer.SetPixel(DX, DY, System.Drawing.Color.FromArgb(255, Bottom.R, Bottom.G, Bottom.B))
                ElseIf Top.A = 255 Then
                    Layer.SetPixel(DX, DY, System.Drawing.Color.FromArgb(255, Top.R, Top.G, Top.B))
                Else
                    '半透明：跟基础层混色，避免把脸整个盖住
                    Dim F As Integer = Top.A
                    Layer.SetPixel(DX, DY, System.Drawing.Color.FromArgb(255,
                        (Top.R * F + Bottom.R * (255 - F)) \ 255,
                        (Top.G * F + Bottom.G * (255 - F)) \ 255,
                        (Top.B * F + Bottom.B * (255 - F)) \ 255))
                End If
            Next
        Next
    End Sub

    ''' <summary>
    ''' 统一到 64x64 的位图；64x32 老皮肤用右侧镜像补齐左臂左腿。
    ''' </summary>
    Private Function NormalizeSkin(Source As System.Drawing.Bitmap) As System.Drawing.Bitmap
        Dim IsLegacy As Boolean = Source.Height < Source.Width
        Dim Result As New System.Drawing.Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppArgb)
        Using g As System.Drawing.Graphics = System.Drawing.Graphics.FromImage(Result)
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None
            g.DrawImage(Source, New System.Drawing.Rectangle(0, 0, 64, 64))
        End Using
        If IsLegacy Then
            MirrorCopy(Result, 40, 16, 16, 16, 32, 48)
            MirrorCopy(Result, 0, 16, 16, 16, 16, 48)
        End If
        Return Result
    End Function

    ''' <summary>
    ''' 把一块区域左右镜像复制到目标位置。
    ''' </summary>
    Private Sub MirrorCopy(Bmp As System.Drawing.Bitmap, SX As Integer, SY As Integer, W As Integer, H As Integer, DX As Integer, DY As Integer)
        Dim Buffer(W - 1, H - 1) As System.Drawing.Color
        For y As Integer = 0 To H - 1
            For x As Integer = 0 To W - 1
                Buffer(x, y) = Bmp.GetPixel(SX + x, SY + y)
            Next
        Next
        For y As Integer = 0 To H - 1
            For x As Integer = 0 To W - 1
                Bmp.SetPixel(DX + (W - 1 - x), DY + y, Buffer(x, y))
            Next
        Next
    End Sub

    ''' <summary>
    ''' 转成放大过的、可以直接交给 3D 的贴图。
    ''' </summary>
    Private Function ToSource(Bmp As System.Drawing.Bitmap) As BitmapSource
        Dim Big As New System.Drawing.Bitmap(64 * TexScale, 64 * TexScale, System.Drawing.Imaging.PixelFormat.Format32bppArgb)
        Using g As System.Drawing.Graphics = System.Drawing.Graphics.FromImage(Big)
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None
            g.DrawImage(Bmp, New System.Drawing.Rectangle(0, 0, 64 * TexScale, 64 * TexScale))
        End Using
        Dim Result As BitmapSource = CType(CType(New MyBitmap(Big), ImageSource), BitmapSource)
        Result.Freeze()
        Return Result
    End Function

    ''' <summary>
    ''' 判断是否为 3 像素细臂皮肤：细臂在 (47,20) 处是透明的。
    ''' </summary>
    Private Function IsSlimSkin(Baked As System.Drawing.Bitmap) As Boolean
        Try
            Return Baked.GetPixel(47, 20).A = 0
        Catch
            Return False
        End Try
    End Function

    Private Function Face(X As Integer, Y As Integer, W As Integer, H As Integer) As Int32Rect
        Return New Int32Rect(X, Y, W, H)
    End Function

    ''' <summary>
    ''' 添加一个长方体。CX 为水平中心，BottomY 为底部高度，Z 以 0 为中心。
    ''' </summary>
    Private Sub AddBox(Parent As Model3DGroup, Source As BitmapSource,
                       W As Double, H As Double, D As Double, CX As Double, BottomY As Double, CZ As Double,
                       Front As Int32Rect, Back As Int32Rect, LeftFace As Int32Rect, RightFace As Int32Rect,
                       Top As Int32Rect, Bottom As Int32Rect)
        Dim X0 As Double = CX - W / 2, X1 As Double = CX + W / 2
        Dim Y0 As Double = BottomY, Y1 As Double = BottomY + H
        Dim Z0 As Double = CZ - D / 2, Z1 As Double = CZ + D / 2
        '前
        AddQuad(Parent, Source, Front,
                New Point3D(X0, Y0, Z1), New Point3D(X1, Y0, Z1), New Point3D(X1, Y1, Z1), New Point3D(X0, Y1, Z1))
        '后
        AddQuad(Parent, Source, Back,
                New Point3D(X1, Y0, Z0), New Point3D(X0, Y0, Z0), New Point3D(X0, Y1, Z0), New Point3D(X1, Y1, Z0))
        '右（朝 +X）
        AddQuad(Parent, Source, RightFace,
                New Point3D(X1, Y0, Z1), New Point3D(X1, Y0, Z0), New Point3D(X1, Y1, Z0), New Point3D(X1, Y1, Z1))
        '左（朝 -X）
        AddQuad(Parent, Source, LeftFace,
                New Point3D(X0, Y0, Z0), New Point3D(X0, Y0, Z1), New Point3D(X0, Y1, Z1), New Point3D(X0, Y1, Z0))
        '顶
        AddQuad(Parent, Source, Top,
                New Point3D(X0, Y1, Z1), New Point3D(X1, Y1, Z1), New Point3D(X1, Y1, Z0), New Point3D(X0, Y1, Z0))
        '底
        AddQuad(Parent, Source, Bottom,
                New Point3D(X0, Y0, Z0), New Point3D(X1, Y0, Z0), New Point3D(X1, Y0, Z1), New Point3D(X0, Y0, Z1))
    End Sub

    ''' <summary>
    ''' 把头部第二层整层按 alpha 混进头部贴图（不透明盖住、透明保留、半透明混合）。
    ''' </summary>
    Private Sub BakeHead(Into As System.Drawing.Bitmap, Normal As System.Drawing.Bitmap)
        BakeOverlayFull(Into, Normal, 32, 0, 8, 8, 8, 8)
        BakeOverlayFull(Into, Normal, 32, 0, 24, 8, 8, 8)
        BakeOverlayFull(Into, Normal, 32, 0, 0, 8, 8, 8)
        BakeOverlayFull(Into, Normal, 32, 0, 16, 8, 8, 8)
        BakeOverlayFull(Into, Normal, 32, 0, 8, 0, 8, 8)
        BakeOverlayFull(Into, Normal, 32, 0, 16, 0, 8, 8)
    End Sub

    ''' <summary>不透明/半透明都混进基础层（用于头部）。</summary>
    Private Sub BakeOverlayFull(Into As System.Drawing.Bitmap, Normal As System.Drawing.Bitmap,
                               OX As Integer, OY As Integer, BX As Integer, BY As Integer, W As Integer, H As Integer)
        For y As Integer = 0 To H - 1
            For x As Integer = 0 To W - 1
                Dim TX As Integer = BX + OX + x, TY As Integer = BY + OY + y
                If TX < 0 OrElse TY < 0 OrElse TX >= 64 OrElse TY >= 64 Then Continue For
                Dim Top As System.Drawing.Color = Normal.GetPixel(TX, TY)
                If Top.A = 0 Then Continue For
                Dim Bottom As System.Drawing.Color = Into.GetPixel(BX + x, BY + y)
                If Top.A = 255 Then
                    Into.SetPixel(BX + x, BY + y, System.Drawing.Color.FromArgb(255, Top.R, Top.G, Top.B))
                Else
                    Dim F As Integer = Top.A
                    Into.SetPixel(BX + x, BY + y, System.Drawing.Color.FromArgb(255,
                        (Top.R * F + Bottom.R * (255 - F)) \ 255,
                        (Top.G * F + Bottom.G * (255 - F)) \ 255,
                        (Top.B * F + Bottom.B * (255 - F)) \ 255))
                End If
            Next
        Next
    End Sub

    ''' <summary>
    ''' 把所有叠加层里半透明的像素按 alpha 混进基础层，让刘海这类细节柔和地贴在脸上。
    ''' </summary>
    Private Sub BakeAll(Into As System.Drawing.Bitmap, Normal As System.Drawing.Bitmap)
        BakeOverlay(Into, Normal, 32, 0, 8, 8, 8, 8)
        BakeOverlay(Into, Normal, 32, 0, 24, 8, 8, 8)
        BakeOverlay(Into, Normal, 32, 0, 0, 8, 8, 8)
        BakeOverlay(Into, Normal, 32, 0, 16, 8, 8, 8)
        BakeOverlay(Into, Normal, 32, 0, 8, 0, 8, 8)
        BakeOverlay(Into, Normal, 32, 0, 16, 0, 8, 8)
        BakeOverlay(Into, Normal, 0, 16, 20, 20, 8, 12)
        BakeOverlay(Into, Normal, 0, 16, 32, 20, 8, 12)
        BakeOverlay(Into, Normal, 0, 16, 16, 20, 4, 12)
        BakeOverlay(Into, Normal, 0, 16, 28, 20, 4, 12)
        BakeOverlay(Into, Normal, 0, 16, 20, 16, 8, 4)
        BakeOverlay(Into, Normal, 0, 16, 28, 16, 8, 4)
        BakeOverlay(Into, Normal, 0, 16, 44, 20, 4, 12)
        BakeOverlay(Into, Normal, 0, 16, 52, 20, 4, 12)
        BakeOverlay(Into, Normal, 0, 16, 40, 20, 4, 12)
        BakeOverlay(Into, Normal, 0, 16, 48, 20, 4, 12)
        BakeOverlay(Into, Normal, 0, 16, 44, 16, 4, 4)
        BakeOverlay(Into, Normal, 0, 16, 48, 16, 4, 4)
        BakeOverlay(Into, Normal, 0, 16, 4, 20, 4, 12)
        BakeOverlay(Into, Normal, 0, 16, 12, 20, 4, 12)
        BakeOverlay(Into, Normal, 0, 16, 0, 20, 4, 12)
        BakeOverlay(Into, Normal, 0, 16, 8, 20, 4, 12)
        BakeOverlay(Into, Normal, 0, 16, 4, 16, 4, 4)
        BakeOverlay(Into, Normal, 0, 16, 8, 16, 4, 4)
        BakeOverlay(Into, Normal, 16, 0, 36, 52, 4, 12)
        BakeOverlay(Into, Normal, 16, 0, 44, 52, 4, 12)
        BakeOverlay(Into, Normal, 16, 0, 32, 52, 4, 12)
        BakeOverlay(Into, Normal, 16, 0, 40, 52, 4, 12)
        BakeOverlay(Into, Normal, 16, 0, 36, 48, 4, 4)
        BakeOverlay(Into, Normal, 16, 0, 40, 48, 4, 4)
        BakeOverlay(Into, Normal, -16, 0, 20, 52, 4, 12)
        BakeOverlay(Into, Normal, -16, 0, 28, 52, 4, 12)
        BakeOverlay(Into, Normal, -16, 0, 16, 52, 4, 12)
        BakeOverlay(Into, Normal, -16, 0, 24, 52, 4, 12)
        BakeOverlay(Into, Normal, -16, 0, 20, 48, 4, 4)
        BakeOverlay(Into, Normal, -16, 0, 24, 48, 4, 4)
    End Sub

    ''' <summary>
    ''' 把叠加层某块半透明像素按 alpha 混进基础层同位置。
    ''' </summary>
    Private Sub BakeOverlay(Into As System.Drawing.Bitmap, Normal As System.Drawing.Bitmap,
                            OX As Integer, OY As Integer, BX As Integer, BY As Integer, W As Integer, H As Integer)
        For y As Integer = 0 To H - 1
            For x As Integer = 0 To W - 1
                Dim TX As Integer = BX + OX + x, TY As Integer = BY + OY + y
                If TX < 0 OrElse TY < 0 OrElse TX >= 64 OrElse TY >= 64 Then Continue For
                Dim Top As System.Drawing.Color = Normal.GetPixel(TX, TY)
                If Top.A = 0 OrElse Top.A >= 200 Then Continue For
                Dim Bottom As System.Drawing.Color = Into.GetPixel(BX + x, BY + y)
                Dim F As Integer = Top.A
                Into.SetPixel(BX + x, BY + y, System.Drawing.Color.FromArgb(255,
                    (Top.R * F + Bottom.R * (255 - F)) \ 255,
                    (Top.G * F + Bottom.G * (255 - F)) \ 255,
                    (Top.B * F + Bottom.B * (255 - F)) \ 255))
            Next
        Next
    End Sub

    ''' <summary>
    ''' 逐像素铺一个外壳面：只为叠加层有像素的格子生成小四边形，形成真实镂空轮廓。
    ''' </summary>
    Private Sub AddShellFace(Parent As Model3DGroup, Source As BitmapSource, Chk As System.Drawing.Bitmap,
                             Area As Int32Rect, OX As Integer, OY As Integer,
                             P0 As Point3D, P1 As Point3D, P2 As Point3D, P3 As Point3D)
        Dim CropX As Integer = Math.Max(0, Math.Min((Area.X + OX) * TexScale, Source.PixelWidth - 1))
        Dim CropY As Integer = Math.Max(0, Math.Min((Area.Y + OY) * TexScale, Source.PixelHeight - 1))
        Dim CropW As Integer = Math.Max(1, Math.Min(Area.Width * TexScale, Source.PixelWidth - CropX))
        Dim CropH As Integer = Math.Max(1, Math.Min(Area.Height * TexScale, Source.PixelHeight - CropY))
        Dim Brush As New ImageBrush(New CroppedBitmap(Source, New Int32Rect(CropX, CropY, CropW, CropH))) With {
            .Stretch = Stretch.Fill,
            .TileMode = TileMode.None
        }
        '关键：3D 贴图默认走双线性+多级纹理，64x64 缩到屏幕上半张脸时，眼睛这种 1~2 像素的细节会被糊平
        RenderOptions.SetBitmapScalingMode(Brush, BitmapScalingMode.NearestNeighbor)
        Brush.Freeze()
        Dim Mesh As New MeshGeometry3D
        Dim Positions As New Point3DCollection
        Dim Uvs As New PointCollection
        Dim Indices As New Int32Collection
        For py As Integer = 0 To Area.Height - 1
            For px As Integer = 0 To Area.Width - 1
                Dim SX As Integer = Area.X + OX + px, SY As Integer = Area.Y + OY + py
                If SX < 0 OrElse SY < 0 OrElse SX >= Chk.Width OrElse SY >= Chk.Height Then Continue For
                If Chk.GetPixel(SX, SY).A < 200 Then Continue For
                Dim U0 As Double = px / Area.Width, U1 As Double = (px + 1) / Area.Width
                Dim V0 As Double = 1 - (py + 1) / Area.Height, V1 As Double = 1 - py / Area.Height
                Dim Base As Integer = Positions.Count
                Positions.Add(At(P0, P1, P2, P3, U0, V0))
                Positions.Add(At(P0, P1, P2, P3, U1, V0))
                Positions.Add(At(P0, P1, P2, P3, U1, V1))
                Positions.Add(At(P0, P1, P2, P3, U0, V1))
                Uvs.Add(New Point(U0, 1 - V0))
                Uvs.Add(New Point(U1, 1 - V0))
                Uvs.Add(New Point(U1, 1 - V1))
                Uvs.Add(New Point(U0, 1 - V1))
                Indices.Add(Base) : Indices.Add(Base + 1) : Indices.Add(Base + 2)
                Indices.Add(Base) : Indices.Add(Base + 2) : Indices.Add(Base + 3)
            Next
        Next
        If Positions.Count = 0 Then Return
        Mesh.Positions = Positions
        Mesh.TextureCoordinates = Uvs
        Mesh.TriangleIndices = Indices
        Dim Material As New DiffuseMaterial(Brush)
        Parent.Children.Add(New GeometryModel3D(Mesh, Material) With {.BackMaterial = Material})
    End Sub

    ''' <summary>
    ''' 取面上 (u,v) 处的点：P0 左下、P1 右下、P2 右上、P3 左上。
    ''' </summary>
    Private Function At(P0 As Point3D, P1 As Point3D, P2 As Point3D, P3 As Point3D, U As Double, V As Double) As Point3D
        Dim BX As Double = P0.X * (1 - U) + P1.X * U
        Dim BY As Double = P0.Y * (1 - U) + P1.Y * U
        Dim BZ As Double = P0.Z * (1 - U) + P1.Z * U
        Dim TX As Double = P3.X * (1 - U) + P2.X * U
        Dim TY As Double = P3.Y * (1 - U) + P2.Y * U
        Dim TZ As Double = P3.Z * (1 - U) + P2.Z * U
        Return New Point3D(BX * V + TX * (1 - V), BY * V + TY * (1 - V), BZ * V + TZ * (1 - V))
    End Function

    ''' <summary>
    ''' 用裁剪出的单一面贴图铺一个四边形：贴图本身就是这一面，不再依赖 Viewbox。
    ''' </summary>
    Private Sub AddQuad(Parent As Model3DGroup, Source As BitmapSource, Area As Int32Rect,
                        P0 As Point3D, P1 As Point3D, P2 As Point3D, P3 As Point3D)
        Dim CropX As Integer = Math.Max(0, Math.Min(Area.X * TexScale, Source.PixelWidth - 1))
        Dim CropY As Integer = Math.Max(0, Math.Min(Area.Y * TexScale, Source.PixelHeight - 1))
        Dim CropW As Integer = Math.Max(1, Math.Min(Area.Width * TexScale, Source.PixelWidth - CropX))
        Dim CropH As Integer = Math.Max(1, Math.Min(Area.Height * TexScale, Source.PixelHeight - CropY))
        Dim Brush As New ImageBrush(New CroppedBitmap(Source, New Int32Rect(CropX, CropY, CropW, CropH))) With {
            .Stretch = Stretch.Fill,
            .TileMode = TileMode.None
        }
        RenderOptions.SetBitmapScalingMode(Brush, BitmapScalingMode.NearestNeighbor)
        Brush.Freeze()
        Dim Mesh As New MeshGeometry3D
        Mesh.Positions = New Point3DCollection From {P0, P1, P2, P3}
        Mesh.TextureCoordinates = New PointCollection From {
            New Point(0, 1), New Point(1, 1), New Point(1, 0), New Point(0, 0)}
        Mesh.TriangleIndices = New Int32Collection From {0, 1, 2, 0, 2, 3}
        Dim Material As New DiffuseMaterial(Brush)
        Parent.Children.Add(New GeometryModel3D(Mesh, Material) With {.BackMaterial = Material})
    End Sub

#End Region

#Region "动画"

    Private Sub OnRendering(sender As Object, e As EventArgs)
        If Not IsWalking OrElse Not IsVisible Then
            LastTick = 0
            Return
        End If
        Dim Tick As Integer = Environment.TickCount
        If LastTick = 0 Then
            LastTick = Tick
            Return
        End If
        Dim Delta As Double = (Tick - LastTick) / 1000.0
        LastTick = Tick
        If Delta <= 0 OrElse Delta > 0.5 Then Return
        '一个完整步幅约 0.8 秒
        Phase += Delta * Math.PI * 2 / 0.8
        If Phase > Math.PI * 2 Then Phase -= Math.PI * 2
        Dim Angle As Double = Math.Sin(Phase) * 30
        R_ArmRotation.Angle = -Angle
        L_ArmRotation.Angle = Angle
        R_LegRotation.Angle = Angle
        L_LegRotation.Angle = -Angle
    End Sub

#End Region

End Class
