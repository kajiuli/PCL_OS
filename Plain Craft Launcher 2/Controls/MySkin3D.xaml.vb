Imports System.Windows.Media.Media3D

''' <summary>
''' 以 3D 方式渲染玩家皮肤，播放走路的摆臂摆腿动画，并支持鼠标拖动转视角。
''' </summary>
Public Class MySkin3D

    '模型尺寸以皮肤像素为单位，整体高 32 像素
    Private Const PivotY As Double = 16 '整体旋转的支点高度
    Private Const TexScale As Integer = 8 '贴图放大倍数，减轻 3D 线性过滤带来的模糊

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
        YawRotation.Angle = DragYaw + (NowPos.X - DragStart.X) * 0.8
        PitchRotation.Angle = Math.Max(-35, Math.Min(35, DragPitch + (NowPos.Y - DragStart.Y) * 0.4))
    End Sub

    Private Sub PanBack_MouseLeftButtonUp(sender As Object, e As MouseButtonEventArgs) Handles Me.MouseLeftButtonUp
        If Not IsDragging Then Return
        IsDragging = False
        ReleaseMouseCapture()
        e.Handled = True
    End Sub

    Private Sub PanBack_MouseLeave(sender As Object, e As MouseEventArgs) Handles Me.MouseLeave
        If IsDragging AndAlso Not IsMouseCaptured Then IsDragging = False
    End Sub

#End Region

#Region "建模"

    ''' <summary>
    ''' 重新建模。以皮肤像素为 1 单位，整体高 32 单位。
    ''' </summary>
    Private Sub Build()
        If SkinBitmap Is Nothing OrElse SkinBitmap.Pic Is Nothing Then Return
        BodyGroup.Children.Clear()
        R_ArmGroup.Children.Clear()
        L_ArmGroup.Children.Clear()
        R_LegGroup.Children.Clear()
        L_LegGroup.Children.Clear()

        'WPF 的 3D 贴图不支持逐像素透明，未烘焙的叠加层会把透明像素画成纯黑，
        '所以这里先把帽子 / 外套 / 袖子 / 裤子层混合进基础层
        Dim Baked As System.Drawing.Bitmap = BakeOverlay(SkinBitmap.Pic)
        '放大后再贴，避免 64 像素的贴图被线性过滤糊成一片
        Dim Big As New System.Drawing.Bitmap(64 * TexScale, 64 * TexScale, System.Drawing.Imaging.PixelFormat.Format32bppArgb)
        Using g As System.Drawing.Graphics = System.Drawing.Graphics.FromImage(Big)
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None
            g.DrawImage(Baked, New System.Drawing.Rectangle(0, 0, 64 * TexScale, 64 * TexScale))
        End Using
        Dim Source As BitmapSource = CType(CType(New MyBitmap(Big), ImageSource), BitmapSource)
        Source.Freeze()
        Dim IsSlim As Boolean = IsSlimSkin(Baked)

        '头
        AddBox(BodyGroup, Source, 8, 8, 8, 0, 24, 0,
               Face(8, 8, 8, 8), Face(24, 8, 8, 8), Face(0, 8, 8, 8), Face(16, 8, 8, 8),
               Face(8, 0, 8, 8), Face(16, 0, 8, 8))
        '身体
        AddBox(BodyGroup, Source, 8, 12, 4, 0, 12, 0,
               Face(20, 20, 8, 12), Face(32, 20, 8, 12), Face(16, 20, 4, 12), Face(28, 20, 4, 12),
               Face(20, 16, 8, 4), Face(28, 16, 8, 4))

        '右臂（画面左侧）
        Dim ArmW As Double = If(IsSlim, 3, 4)
        Dim ArmCX As Double = -(4 + ArmW / 2)
        If IsSlim Then
            AddBox(R_ArmGroup, Source, 3, 12, 4, ArmCX, 12, 0,
                   Face(44, 20, 3, 12), Face(51, 20, 3, 12), Face(40, 20, 4, 12), Face(47, 20, 4, 12),
                   Face(44, 16, 3, 4), Face(47, 16, 3, 4))
        Else
            AddBox(R_ArmGroup, Source, 4, 12, 4, ArmCX, 12, 0,
                   Face(44, 20, 4, 12), Face(52, 20, 4, 12), Face(40, 20, 4, 12), Face(48, 20, 4, 12),
                   Face(44, 16, 4, 4), Face(48, 16, 4, 4))
        End If

        '左臂
        If IsSlim Then
            AddBox(L_ArmGroup, Source, 3, 12, 4, 4 + ArmW / 2, 12, 0,
                   Face(36, 52, 3, 12), Face(43, 52, 3, 12), Face(32, 52, 4, 12), Face(39, 52, 4, 12),
                   Face(36, 48, 3, 4), Face(39, 48, 3, 4))
        Else
            AddBox(L_ArmGroup, Source, 4, 12, 4, 6, 12, 0,
                   Face(36, 52, 4, 12), Face(44, 52, 4, 12), Face(32, 52, 4, 12), Face(40, 52, 4, 12),
                   Face(36, 48, 4, 4), Face(40, 48, 4, 4))
        End If

        '右腿
        AddBox(R_LegGroup, Source, 4, 12, 4, -2, 0, 0,
               Face(4, 20, 4, 12), Face(12, 20, 4, 12), Face(0, 20, 4, 12), Face(8, 20, 4, 12),
               Face(4, 16, 4, 4), Face(8, 16, 4, 4))
        '左腿
        AddBox(L_LegGroup, Source, 4, 12, 4, 2, 0, 0,
               Face(20, 52, 4, 12), Face(28, 52, 4, 12), Face(16, 52, 4, 12), Face(24, 52, 4, 12),
               Face(20, 48, 4, 4), Face(24, 48, 4, 4))

        IsWalking = True
    End Sub

    ''' <summary>
    ''' 把皮肤统一到 64x64（部分皮肤文件是放大过的），再把叠加层按透明度混合进基础层。
    ''' </summary>
    Private Function BakeOverlay(Source As System.Drawing.Bitmap) As System.Drawing.Bitmap
        Dim IsLegacy As Boolean = Source.Height < Source.Width '64x32 的老皮肤
        Dim Result As New System.Drawing.Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppArgb)
        Using g As System.Drawing.Graphics = System.Drawing.Graphics.FromImage(Result)
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None
            g.DrawImage(Source, New System.Drawing.Rectangle(0, 0, 64, 64))
        End Using
        If IsLegacy Then
            '老皮肤没有左臂左腿，用右边镜像一份
            MirrorCopy(Result, 40, 16, 16, 16, 32, 48)
            MirrorCopy(Result, 0, 16, 16, 16, 16, 48)
            Return Result
        End If
        '头（叠加层在 y+32）
        BlendLayer(Result, 8, 8, 8, 8, 0, 32)
        BlendLayer(Result, 24, 8, 8, 8, 0, 32)
        BlendLayer(Result, 0, 8, 8, 8, 0, 32)
        BlendLayer(Result, 16, 8, 8, 8, 0, 32)
        BlendLayer(Result, 8, 0, 8, 8, 0, 32)
        BlendLayer(Result, 16, 0, 8, 8, 0, 32)
        '身体（y+16）
        BlendLayer(Result, 20, 20, 8, 12, 0, 16)
        BlendLayer(Result, 32, 20, 8, 12, 0, 16)
        BlendLayer(Result, 16, 20, 4, 12, 0, 16)
        BlendLayer(Result, 28, 20, 4, 12, 0, 16)
        BlendLayer(Result, 20, 16, 8, 4, 0, 16)
        BlendLayer(Result, 28, 16, 8, 4, 0, 16)
        '右臂（y+16）
        BlendLayer(Result, 44, 20, 4, 12, 0, 16)
        BlendLayer(Result, 52, 20, 4, 12, 0, 16)
        BlendLayer(Result, 40, 20, 4, 12, 0, 16)
        BlendLayer(Result, 48, 20, 4, 12, 0, 16)
        BlendLayer(Result, 44, 16, 4, 4, 0, 16)
        BlendLayer(Result, 48, 16, 4, 4, 0, 16)
        '右腿（y+16）
        BlendLayer(Result, 4, 20, 4, 12, 0, 16)
        BlendLayer(Result, 12, 20, 4, 12, 0, 16)
        BlendLayer(Result, 0, 20, 4, 12, 0, 16)
        BlendLayer(Result, 8, 20, 4, 12, 0, 16)
        BlendLayer(Result, 4, 16, 4, 4, 0, 16)
        BlendLayer(Result, 8, 16, 4, 4, 0, 16)
        '左臂（x+16）
        BlendLayer(Result, 36, 52, 4, 12, 16, 0)
        BlendLayer(Result, 44, 52, 4, 12, 16, 0)
        BlendLayer(Result, 32, 52, 4, 12, 16, 0)
        BlendLayer(Result, 40, 52, 4, 12, 16, 0)
        BlendLayer(Result, 36, 48, 4, 4, 16, 0)
        BlendLayer(Result, 40, 48, 4, 4, 16, 0)
        '左腿（x-16）
        BlendLayer(Result, 20, 52, 4, 12, -16, 0)
        BlendLayer(Result, 28, 52, 4, 12, -16, 0)
        BlendLayer(Result, 16, 52, 4, 12, -16, 0)
        BlendLayer(Result, 24, 52, 4, 12, -16, 0)
        BlendLayer(Result, 20, 48, 4, 4, -16, 0)
        BlendLayer(Result, 24, 48, 4, 4, -16, 0)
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
    ''' 把偏移区域内的非透明像素混合到目标矩形。
    ''' </summary>
    Private Sub BlendLayer(Bmp As System.Drawing.Bitmap, BX As Integer, BY As Integer, W As Integer, H As Integer, OX As Integer, OY As Integer)
        For y As Integer = 0 To H - 1
            For x As Integer = 0 To W - 1
                Dim SX As Integer = BX + OX + x, SY As Integer = BY + OY + y
                If SX < 0 OrElse SY < 0 OrElse SX >= Bmp.Width OrElse SY >= Bmp.Height Then Continue For
                Dim Top As System.Drawing.Color = Bmp.GetPixel(SX, SY)
                If Top.A = 0 Then Continue For
                Dim Bottom As System.Drawing.Color = Bmp.GetPixel(BX + x, BY + y)
                Dim F As Integer = Top.A
                Bmp.SetPixel(BX + x, BY + y, System.Drawing.Color.FromArgb(255,
                    (Top.R * F + Bottom.R * (255 - F)) \ 255,
                    (Top.G * F + Bottom.G * (255 - F)) \ 255,
                    (Top.B * F + Bottom.B * (255 - F)) \ 255))
            Next
        Next
    End Sub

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
    ''' 区域顺序：前、后、左、右、顶、底。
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
