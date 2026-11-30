using System;
using System.Linq;
using System.IO;
using System.Xml;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace please
{
    public partial class Window1 : Window
	{
    	[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
		
		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool IsWindowVisible(IntPtr hWnd);
		
		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool GetWindowRect(IntPtr hWnd, out VDObject.RECT lpRect);
		
		private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    	[DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;
        	
        public List<VDObject> gameObjects = new List<VDObject>();
        public Dictionary<string, BitmapSource> spinmem = new Dictionary<string, BitmapSource>();
        public Dictionary<string, VDFrameData> masterFrames = new Dictionary<string, VDFrameData>();
        
        public int ScreenWidth = 200;
        public int ScreenHeight = 200;
        
        private int frameCount = 0;
        private float fps = 0;
        private long last = 0;
        private Stopwatch sw = new Stopwatch();
        private DispatcherTimer gameTimer;

        // Mouse dragging, tweening, and throw velocity fields
        private bool isDragging = false;
        private Point targetWindowPos;
        private Point lastMouseScreenPos;
        private Point previousMouseScreenPos;
        private Stopwatch throwStopwatch = new Stopwatch();

        public Window1()
        {
            InitializeComponent();

            this.ShowInTaskbar = false;
		    this.WindowStyle = WindowStyle.None;
		    this.ResizeMode = ResizeMode.NoResize;
            
            // Force crisp pixel scaling for retro art
            RenderOptions.SetBitmapScalingMode(GameCanvas, BitmapScalingMode.NearestNeighbor);

            // Wire up non-blocking custom mouse handlers
            this.MouseLeftButtonDown += Window_MouseLeftButtonDown;
            this.MouseLeftButtonUp += Window_MouseLeftButtonUp;
            this.MouseMove += Window_MouseMove;

            TitleState();

            gameTimer = new DispatcherTimer();
            gameTimer.Interval = TimeSpan.FromMilliseconds(16);
            gameTimer.Tick += GameLoopTick;
            gameTimer.Start();

            sw.Start();
            last = sw.ElapsedMilliseconds;
        }
		
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            // Get the window handle (HWND)
            IntPtr hwnd = new WindowInteropHelper(this).Handle;

            // Apply the ToolWindow style and strip the AppWindow style to hide from Alt+Tab
            int extendedStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, (extendedStyle | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW);
        }
        
        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                isDragging = true;
                this.CaptureMouse();

                var screenPoint = PointToScreen(e.GetPosition(this));
                lastMouseScreenPos = screenPoint;
                previousMouseScreenPos = screenPoint;
                throwStopwatch.Restart();

                foreach (var obj in gameObjects)
                {
                    if (obj.IsCurrentWindow)
                    {
                        targetWindowPos = new Point(obj.X, obj.Y);
                    }
                    else
                    {
                        // Switch child sprites to picked_up animation on click
                        obj.PlayAnimation("picked_up");
                    }
                }
            }
        }

        private void Window_MouseMove(object sender, MouseEventArgs e)
        {
            if (isDragging)
            {
                var currentScreenPos = PointToScreen(e.GetPosition(this));
                
                double deltaX = currentScreenPos.X - lastMouseScreenPos.X;
                double deltaY = currentScreenPos.Y - lastMouseScreenPos.Y;

                // Update throw tracking samples
                previousMouseScreenPos = lastMouseScreenPos;
                lastMouseScreenPos = currentScreenPos;
                throwStopwatch.Restart();

                foreach (var obj in gameObjects)
                {
                    if (obj.IsCurrentWindow)
                    {
                        targetWindowPos.X += deltaX;
                        targetWindowPos.Y += deltaY;
                    }
                }
            }
        }

        private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (isDragging)
            {
                isDragging = false;
                this.ReleaseMouseCapture();

                // Calculate throw velocity based on recent motion samples
                double elapsedMs = throwStopwatch.ElapsedMilliseconds;
                if (elapsedMs < 1) elapsedMs = 1;

                double scale = 16.0 / elapsedMs;
                double mouseSensitivity = 1.0; 

                double throwVelX = (lastMouseScreenPos.X - previousMouseScreenPos.X) * scale * mouseSensitivity;
                double throwVelY = (lastMouseScreenPos.Y - previousMouseScreenPos.Y) * scale * mouseSensitivity;

                // Prevent erratic launches if mouse stopped moving before release
                if (elapsedMs > 100 || (Math.Abs(lastMouseScreenPos.X - previousMouseScreenPos.X) < 1 && Math.Abs(lastMouseScreenPos.Y - previousMouseScreenPos.Y) < 1))
                {
                    throwVelX = 0;
                    throwVelY = 0;
                }

                foreach (var obj in gameObjects)
                {
                    if (obj.IsCurrentWindow)
                    {
                        obj.VelocityX = throwVelX;
                        obj.VelocityY = throwVelY;
                    }
                }
            }
        }

        public void TitleState()
        {
            LoadSprites("assets/images/please.xml");
            
            // 1. Desktop Window Container (Handles physics, AI wandering, and screen boundaries)
            VDObject Window = new VDObject("window", "", 200, 200);
            Window.Width = 300;   
            Window.Height = 300;  
            Window.IsCurrentWindow = true;
            Window.EnablePhysics = true;
            Window.GravityScale = 1.0;
            Window.Bounciness = 0.4;  
            Window.IsAIControlled = true;

            Rect workArea = SystemParameters.WorkArea;
            Window.ScreenLeft = workArea.Left - 100;
            Window.ScreenTop = workArea.Top - 150;
            Window.ScreenWidth = workArea.Right + 100;
            Window.GroundLevel = workArea.Bottom; // Keeps it on the taskbar
            
            gameObjects.Add(Window);

            // 2. Inner Sprite Logo (Must stay at local 0,0 relative to the window container!)
            VDObject logo = new VDObject("logo", "", 13, 105);
            logo.Width = 316 / 1.3;   
            logo.Height = 260 / 1.3;  
            logo.EnablePhysics = false; // MUST be false so it doesn't fall independently!
            logo.IsAIControlled = false;
            
            logo.AddAnimationByPrefix("idle", "idle", 24, true, masterFrames);
            logo.AddAnimationByPrefix("picked_up", "picked up", 24, true, masterFrames);
            logo.AddAnimationByPrefix("jump", "jump", 24, true, masterFrames);
            logo.AddAnimationByPrefix("walk", "walk", 24, true, masterFrames);
            logo.AddAnimationByPrefix("sit", "sit", 24, true, masterFrames);
            logo.SetAnimationFlipOffset("idle", 95);
            logo.SetAnimationFlipOffset("picked_up", -18);
			logo.SetAnimationFlipOffset("walk", 80);
			logo.SetAnimationFlipOffset("jump", 65);
			logo.SetAnimationScale("sit", 0.75);
			logo.SetAnimationYOffset("sit", 55);
			logo.SetAnimationFlipOffset("jump", 65);
			logo.ScaleX = -1;
            gameObjects.Add(logo);

            // Initialize WPF window position
            this.Left = Window.X;
            this.Top = Window.Y;
            this.Width = Window.Width;
            this.Height = Window.Height;
            
            // Create the context menu
            ContextMenu petMenu = new ContextMenu();

            // Option 2: Toggle AI (Pause / Resume)
            MenuItem toggleAiItem = new MenuItem();
            toggleAiItem.Header = "Toggle Movement";
            toggleAiItem.Click += (s, e) => {
                VDObject windowObj = gameObjects.FirstOrDefault(o => o.IsCurrentWindow);
                if (windowObj != null)
                {
                    windowObj.IsAIControlled = !windowObj.IsAIControlled;
                    if (!windowObj.IsAIControlled) windowObj.VelocityX = 0;
                }
            };
            petMenu.Items.Add(toggleAiItem);

            // Separator line
            petMenu.Items.Add(new Separator());

            // Option 3: Exit / Close Application
            MenuItem exitItem = new MenuItem();
            exitItem.Header = "Death";
            exitItem.Click += (s, e) => {
                this.Close();
            };
            petMenu.Items.Add(exitItem);

            // Attach the menu to your GameCanvas (or 'this' for the whole window)
            GameCanvas.ContextMenu = petMenu;
        }

        private void GameLoopTick(object sender, EventArgs e)
        {
            VDObject windowObj = gameObjects.FirstOrDefault(o => o.IsCurrentWindow);
            VDObject logoObj = gameObjects.FirstOrDefault(o => !o.IsCurrentWindow);

            // 1. Update physics and AI for all objects
            foreach (var obj in gameObjects)
            {
                if (obj.IsCurrentWindow && isDragging)
                {
                    // Smoothly glide the window toward the target mouse pointer during drag
                    obj.X += (targetWindowPos.X - obj.X) * 0.4;
                    obj.Y += (targetWindowPos.Y - obj.Y) * 0.4;
                    obj.VelocityX = 0;
                    obj.VelocityY = 0;
                }
                else
                {
                    obj.Update();
                }

                // Sync actual WPF Window position to the physics container
                if (obj.IsCurrentWindow) 
                {
                    this.Top = obj.Y;
                    this.Left = obj.X;
                }
            }

            // 2. Lock the inner sprite to local window coordinates and sync animations + ScaleX flipping
            if (windowObj != null && logoObj != null)
            {
                // Keep the inner sprite strictly centered inside the local 300x300 window box (0,0 relative)
                //logoObj.X = (windowObj.Width - logoObj.Width) / 2;
                //logoObj.Y = (windowObj.Height - logoObj.Height) / 2;

                // State-driven animation and direction flipping
                if (isDragging)
                {
                    if (logoObj.Animations.ContainsKey("picked_up"))
                        logoObj.PlayAnimation("picked_up");
                }
                else if (!windowObj.IsGrounded || Math.Abs(windowObj.VelocityY) > 0.5)
                {
                    if (logoObj.Animations.ContainsKey("jump"))
                        logoObj.PlayAnimation("jump");
                }
                else if (Math.Abs(windowObj.VelocityX) > 0.1)
                {
                    if (logoObj.Animations.ContainsKey("walk"))
                        logoObj.PlayAnimation("walk");

                    // Flip ScaleX based on movement direction (-1.0 for left, 1.0 for right)
                    logoObj.ScaleX = windowObj.VelocityX < 0 ? -1.0 : 1.0;
                }
                else
                {
                	if (logoObj.Animations.ContainsKey("idle")){
                	if (!windowObj.IsAIControlled){logoObj.PlayAnimation("sit");}
                    else {logoObj.PlayAnimation("idle");}
                	}
                }
            }
			List<VDObject.RECT> openWindows = new List<VDObject.RECT>();

		    EnumWindows(delegate (IntPtr hWnd, IntPtr lParam) {
		        if (IsWindowVisible(hWnd))
		        {
		            VDObject.RECT rect;
		            GetWindowRect(hWnd, out rect);
		            // Filter out zero-size or off-screen windows, and ignore your own pet window handle if desired
		            if (rect.Right - rect.Left > 100 && rect.Bottom - rect.Top > 100)
		            {
		                openWindows.Add(rect);
		            }
		        }
		        return true;
		    }, IntPtr.Zero);
		
		    // Pass the window rects to your game objects
		    foreach (var obj in gameObjects)
		    {
		        obj.ActiveWindows = openWindows;
		        obj.Update();
		    }
            // 3. Render all objects to the canvas
            RenderSprites();

            // 4. Calculate FPS
            frameCount++;
            long now = sw.ElapsedMilliseconds;
            if (now - last >= 1000)
            {
                fps = frameCount * 1000f / (now - last);
                frameCount = 0;
                last = now;
            }
        }
        public void AddObject(VDObject obj) 
        {
            gameObjects.Add(obj);
        }

        public void RemoveObject(string name) 
        {
            gameObjects.RemoveAll(o => o.Name == name);
        }

        public void RenderSprites()
        {
            GameCanvas.Children.Clear();
        
            foreach (var obj in gameObjects)
            {
                if (!obj.Visible) continue;
                if (obj.IsCurrentWindow) continue;
                
                if (spinmem.ContainsKey(obj.SpriteKey))
                {
                    Image img = new Image();
                    img.Source = spinmem[obj.SpriteKey];
                    
                    double renderWidth = img.Source.Width;
                    double renderHeight = img.Source.Height;
                    double offsetX = 0;
                    double offsetY = 0;
                    double masterW = 0;
                    double masterH = 0;

                    if (obj.CurrentFrameData != null)
                    {
                        double fileWidth = obj.CurrentFrameData.Width;
                        double fileHeight = obj.CurrentFrameData.Height;

                        double frameNativeW = obj.CurrentFrameData.FrameWidth > 0 ? obj.CurrentFrameData.FrameWidth : fileWidth;
                        double frameNativeH = obj.CurrentFrameData.FrameHeight > 0 ? obj.CurrentFrameData.FrameHeight : fileHeight;

                        masterW = obj.Width > 0 ? obj.Width : frameNativeW;
                        masterH = obj.Height > 0 ? obj.Height : frameNativeH;

                        double scaleRatioX = masterW / frameNativeW;
                        double scaleRatioY = masterH / frameNativeH;

                        renderWidth = fileWidth * scaleRatioX;
                        renderHeight = fileHeight * scaleRatioY;

                        offsetX = obj.CurrentFrameData.FrameX * scaleRatioX;
                        offsetY = obj.CurrentFrameData.FrameY * scaleRatioY;
                    }
                    else
                    {
                        masterW = obj.Width > 0 ? obj.Width : renderWidth;
                        masterH = obj.Height > 0 ? obj.Height : renderHeight;
                    }

                    img.Width = renderWidth;
                    img.Height = renderHeight;
                    img.Opacity = obj.Alpha;

                    // X Mirror offset lookup
                    double finalOffsetX = offsetX;
                    if (obj.ScaleX < 0)
                    {
                        double customOffsetX = 0;
                        if (obj.AnimationFlipOffsets != null && obj.AnimationFlipOffsets.ContainsKey(obj.CurrentAnimation))
                        {
                            customOffsetX = obj.AnimationFlipOffsets[obj.CurrentAnimation];
                        }
                        
                        finalOffsetX = masterW - offsetX - customOffsetX;
                    }

                    // Y Custom offset lookup
                    double finalOffsetY = offsetY;
                    if (obj.AnimationYOffsets != null && obj.AnimationYOffsets.ContainsKey(obj.CurrentAnimation))
                    {
                        finalOffsetY += obj.AnimationYOffsets[obj.CurrentAnimation];
                    }

                    // --- PER-ANIMATION SCALE MULTIPLIER ---
                    double animScaleMultiplier = 1.0;
                    if (obj.AnimationScales != null && obj.AnimationScales.ContainsKey(obj.CurrentAnimation))
                    {
                        animScaleMultiplier = obj.AnimationScales[obj.CurrentAnimation];
                    }

                    double finalScaleX = obj.ScaleX * animScaleMultiplier;
                    double finalScaleY = obj.ScaleY * animScaleMultiplier;

                    ScaleTransform scaleTransform = new ScaleTransform(finalScaleX, finalScaleY);

                    if (obj.Rotation != 0)
                    {
                        TransformGroup group = new TransformGroup();
                        group.Children.Add(scaleTransform);
                        group.Children.Add(new RotateTransform(obj.Rotation, renderWidth / 2, renderHeight / 2));
                        img.RenderTransform = group;
                    }
                    else
                    {
                        img.RenderTransform = scaleTransform;
                    }

                    Canvas.SetLeft(img, obj.X + finalOffsetX);
                    Canvas.SetTop(img, obj.Y + finalOffsetY);

                    GameCanvas.Children.Add(img);
                }
            }
        }   
          
        public void LoadSprites(string xmlPath)
        {
            if (!File.Exists(xmlPath))
            {
                MessageBox.Show("Cant Find XML: " + xmlPath);
                return;
            }

            XmlDocument doc = new XmlDocument();
            doc.Load(xmlPath);
            
            XmlNode atlasNode = doc.SelectSingleNode("//TextureAtlas");
            string imagePath = atlasNode.Attributes["imagePath"].Value;

            string[] matches = Directory.GetFiles(".", imagePath, SearchOption.AllDirectories);
            if (matches.Length == 0)
            {
                matches = Directory.GetFiles("assets", imagePath, SearchOption.AllDirectories);
            }

            if (matches.Length == 0)
            {
                MessageBox.Show("Cant Find Image Texture: " + imagePath);
                return;
            }

            string finalImagePath = matches.First();
            
            BitmapImage spriteSheet = new BitmapImage();
            spriteSheet.BeginInit();
            spriteSheet.UriSource = new Uri(Path.GetFullPath(finalImagePath), UriKind.Absolute);
            spriteSheet.CacheOption = BitmapCacheOption.OnLoad;
            spriteSheet.EndInit();

            XmlNodeList nodes = doc.SelectNodes("//SubTexture");
            string filename = Path.GetFileName(finalImagePath);

            foreach (XmlNode node in nodes) 
            {
                string name = node.Attributes["name"].Value;
                string spritename = filename + name;

                int x = int.Parse(node.Attributes["x"].Value);
                int y = int.Parse(node.Attributes["y"].Value);
                int width = int.Parse(node.Attributes["width"].Value);
                int height = int.Parse(node.Attributes["height"].Value);

                double frameX = node.Attributes["frameX"	] != null ? double.Parse(node.Attributes["frameX"].Value) : 0;
                double frameY = node.Attributes["frameY"] != null ? double.Parse(node.Attributes["frameY"].Value) : 0;
                double frameWidth = node.Attributes["frameWidth"] != null ? double.Parse(node.Attributes["frameWidth"].Value) : width;
                double frameHeight = node.Attributes["frameHeight"] != null ? double.Parse(node.Attributes["frameHeight"].Value) : height;

                CroppedBitmap subSprite = new CroppedBitmap(spriteSheet, new Int32Rect(x, y, width, height));
                spinmem[spritename] = subSprite;

                masterFrames[spritename] = new VDFrameData(spritename, x, y, width, height, frameX, frameY, frameWidth, frameHeight);
            }
        }
    }
}