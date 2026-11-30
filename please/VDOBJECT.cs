using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace please
{
    public class VDFrameData
    {
        public string Key { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double FrameX { get; set; }
        public double FrameY { get; set; }
        public double FrameWidth { get; set; }
        public double FrameHeight { get; set; }

        public VDFrameData(string key, double x, double y, double width, double height, double frameX, double frameY, double frameWidth, double frameHeight)
        {
            Key = key;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            FrameX = frameX;
            FrameY = frameY;
            FrameWidth = frameWidth;
            FrameHeight = frameHeight;
        }
    }

    public class VDAnimation
    {
        public string Name { get; set; }
        public List<VDFrameData> Frames { get; set; }
        public int FrameRate { get; set; }
        public bool Loop { get; set; }

        public VDAnimation(string name, List<VDFrameData> frames, int frameRate, bool loop)
        {
            Name = name;
            Frames = frames;
            FrameRate = frameRate;
            Loop = loop;
        }
    }

    public class VDObject
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hWnd);
        
        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
        
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        public string Name { get; set; }
        public string SpriteKey { get; set; }

        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }

        public double ScaleX { get; set; }
        public double ScaleY { get; set; }
        public double Alpha { get; set; }
        public double Rotation { get; set; }
        public bool Visible { get; set; }

        public double VelocityX { get; set; }
        public double VelocityY { get; set; }
        public double AccelerationX { get; set; }
        public double AccelerationY { get; set; }
        public double GravityScale { get; set; }
        public bool EnablePhysics { get; set; }
        
        public double ScreenLeft { get; set; }
        public double ScreenTop { get; set; }
        public double ScreenWidth { get; set; }
        public double GroundLevel { get; set; }
        public double Bounciness { get; set; }
        
        public bool IsCurrentWindow { get; set; }

        // Animation System Fields
        public Dictionary<string, VDAnimation> Animations { get; set; }
        public string CurrentAnimation { get; private set; }
        public int CurrentAnimFrame { get; private set; }
        public bool AnimFinished { get; private set; }
        public VDFrameData CurrentFrameData { get; private set; }
        private double animTimer;

        // Per-Animation Custom Offset Dictionaries
        public Dictionary<string, double> AnimationFlipOffsets { get; set; }
        public Dictionary<string, double> AnimationYOffsets { get; set; }
        public Dictionary<string, double> AnimationScales { get; set; }

        // AI Movement & Window Collision Fields
        public List<RECT> ActiveWindows { get; set; }
        public bool IsAIControlled;
        private double aiDecisionTimer;
        private double aiNextDecisionInterval;
        private int currentAiState; // 0 = Left, 1 = Right, 2 = Idle
        private Random aiRand;
        public bool IsGrounded { get; private set; }

        public VDObject(string name, string spriteKey, double x, double y, double width = 0, double height = 0)
        {
            Name = name;
            SpriteKey = spriteKey;
            X = x;
            Y = y;
            Width = width;
            Height = height;

            ScaleX = 1.0;
            ScaleY = 1.0;
            Alpha = 1.0;
            Rotation = 0.0;
            Visible = true;

            VelocityX = 0.0;
            VelocityY = 0.0;
            AccelerationX = 0.0;
            AccelerationY = 0.0;
            GravityScale = 1.0;
            EnablePhysics = false;
            
            ScreenLeft = 0;
            ScreenTop = 0;
            ScreenWidth = 1920;
            GroundLevel = 1080;
            Bounciness = 0.4;
            IsCurrentWindow = false;

            Animations = new Dictionary<string, VDAnimation>();
            AnimationFlipOffsets = new Dictionary<string, double>();
            AnimationYOffsets = new Dictionary<string, double>();
            AnimationScales = new Dictionary<string, double>();

            CurrentAnimation = "";
            CurrentAnimFrame = 0;
            AnimFinished = false;
            CurrentFrameData = null;
            animTimer = 0;

            IsAIControlled = false;
            aiDecisionTimer = 0.0;
            aiNextDecisionInterval = 2.0;
            currentAiState = 2;
            aiRand = new Random();
            IsGrounded = false;
            ActiveWindows = new List<RECT>();
        }

        public void SetAnimationFlipOffset(string animName, double offset)
        {
            AnimationFlipOffsets[animName] = offset;
        }

        public void SetAnimationYOffset(string animName, double offset)
        {
            AnimationYOffsets[animName] = offset;
        }

        public void SetAnimationScale(string animName, double scale)
        {
            AnimationScales[animName] = scale;
        }

        public void SetScale(double scale)
        {
            ScaleX = scale;
            ScaleY = scale;
        }

        public void AddAnimationByPrefix(string animName, string prefix, int frameRate, bool loop, Dictionary<string, VDFrameData> masterFrames)
        {
            var matchingFrames = masterFrames.Values
                .Where(f => f.Key.Contains(prefix))
                .OrderBy(f => f.Key)
                .ToList();

            if (matchingFrames.Count > 0)
            {
                foreach (var frame in matchingFrames)
                {
                    if (frame.FrameWidth <= 0) frame.FrameWidth = frame.Width;
                    if (frame.FrameHeight <= 0) frame.FrameHeight = frame.Height;
                }

                Animations[animName] = new VDAnimation(animName, matchingFrames, frameRate, loop);

                if (string.IsNullOrEmpty(CurrentAnimation))
                {
                    PlayAnimation(animName);
                }
            }
        }

        public void PlayAnimation(string animName, bool force = false)
        {
            if (Animations.ContainsKey(animName))
            {
                if (CurrentAnimation != animName || force)
                {
                    CurrentAnimation = animName;
                    CurrentAnimFrame = 0;
                    animTimer = 0;
                    AnimFinished = false;
                    
                    var anim = Animations[animName];
                    if (anim.Frames.Count > 0)
                    {
                        CurrentFrameData = anim.Frames[0];
                        SpriteKey = CurrentFrameData.Key;
                    }
                }
            }
        }

        public virtual void Update()
        {
            // Update Animation Frames
            if (!string.IsNullOrEmpty(CurrentAnimation) && Animations.ContainsKey(CurrentAnimation))
            {
                var anim = Animations[CurrentAnimation];
                if (anim.FrameRate > 0 && anim.Frames.Count > 0)
                {
                    double frameDuration = 1.0 / anim.FrameRate;
                    animTimer += 0.016; // 60 FPS tick approximation

                    if (animTimer >= frameDuration)
                    {
                        animTimer = 0;
                        CurrentAnimFrame++;

                        if (CurrentAnimFrame >= anim.Frames.Count)
                        {
                            if (anim.Loop)
                            {
                                CurrentAnimFrame = 0;
                            }
                            else
                            {
                                CurrentAnimFrame = anim.Frames.Count - 1;
                                AnimFinished = true;
                            }
                        }

                        CurrentFrameData = anim.Frames[CurrentAnimFrame];
                        SpriteKey = CurrentFrameData.Key;
                    }
                }
            }

            // 1. Get accurate native dimensions for the current frame
            double currentWidth = Width > 0 ? Width : (CurrentFrameData != null ? (CurrentFrameData.FrameWidth > 0 ? CurrentFrameData.FrameWidth : CurrentFrameData.Width) : 300);
            double currentHeight = Height > 0 ? Height : (CurrentFrameData != null ? (CurrentFrameData.FrameHeight > 0 ? CurrentFrameData.FrameHeight : CurrentFrameData.Height) : 300);

            // 2. Determine active target floor (GroundLevel or Top of any overlapping window)
            double targetFloor = GroundLevel;
            bool foundValidPlatform = false;

            if (ActiveWindows != null)
            {
                foreach (var win in ActiveWindows)
                {
                    // Check horizontal overlap with window bounds
                    if (X + currentWidth > win.Left && X < win.Right)
                    {
                        double winTop = win.Top;
                        // Check if pet's feet are right above or touching the window top edge
                        if (Y + currentHeight <= winTop + 10 && Y + currentHeight + VelocityY >= winTop)
                        {
                            if (winTop <= targetFloor)
                            {
                                targetFloor = winTop;
                                foundValidPlatform = true;
                            }
                        }
                    }
                }
            }

            // If we are near or above ground level, ground level is our platform
            if (Y + currentHeight <= GroundLevel + 10 && Y + currentHeight + VelocityY >= GroundLevel)
            {
                targetFloor = GroundLevel;
                foundValidPlatform = true;
            }

            // 3. Physics & Platform Check
            if (EnablePhysics)
            {
                const double baseGravity = 0.3;
                const double dt = 0.016; // Fixed 60 FPS time step equivalent

                AccelerationY = baseGravity * GravityScale;
                VelocityX += AccelerationX;
                VelocityY += AccelerationY * dt * 60.0;

                // Predict next position
                double nextY = Y + VelocityY;

                // Check if next position hits a platform/floor
                if (nextY + currentHeight >= targetFloor && VelocityY >= 0)
                {
                    Y = targetFloor - currentHeight;
                    IsGrounded = true;

                    if (targetFloor == GroundLevel && Math.Abs(VelocityY) > 1.0)
                    {
                        VelocityY = -VelocityY * Bounciness;
                        IsGrounded = false;
                    }
                    else
                    {
                        VelocityY = 0;

                        // --- RULE-BASED AI MOVEMENT WHEN GROUNDED ---
                        if (IsAIControlled)
                        {
                            aiDecisionTimer += 0.016;

                            if (currentAiState == 0) VelocityX = -2.0;
                            else if (currentAiState == 1) VelocityX = 2.0;
                            else VelocityX = 0.0;

                            if (aiDecisionTimer >= aiNextDecisionInterval)
                            {
                                aiDecisionTimer = 0.0;
                                int previousState = currentAiState;
                                int choice = aiRand.Next(0, 4);

                                if (X <= ScreenLeft) choice = 1;
                                else if (X + currentWidth >= ScreenWidth) choice = 0;

                                if (choice == previousState && (choice == 0 || choice == 1))
                                {
                                    choice = aiRand.Next(0, 2) == 0 ? 2 : 3; 
                                }

                                currentAiState = choice;

                                if (currentAiState == 0) VelocityX = -2.0;
                                else if (currentAiState == 1) VelocityX = 2.0;
                                else VelocityX = 0.0;

                                if (choice == 0 || choice == 1)
                                {
                                    aiNextDecisionInterval = aiRand.NextDouble() * 1.5 + 2.0;
                                }
                                else if (choice == 2)
                                {
                                    aiNextDecisionInterval = aiRand.NextDouble() * 1.0 + 1.0;
                                }
                                else // Jump
                                {
                                    currentAiState = 2; 
                                    VelocityX = 0.0;
                                    VelocityY = -10.0;
                                    IsGrounded = false;
                                    aiNextDecisionInterval = aiRand.NextDouble() * 1.0 + 2.0;
                                }
                            }
                        }
                    }
                }
                else
                {
                    IsGrounded = false;
                    Y = nextY; // Safe to apply vertical movement if no collision
                }

                // If we were grounded, but the platform moved away or we walked off the edge:
                if (IsGrounded && !foundValidPlatform && Y + currentHeight < GroundLevel)
                {
                    IsGrounded = false;
                }
            }
            else
            {
                Y += VelocityY;
            }

            // Apply friction/deceleration if AI is disabled and grounded
            if (!IsAIControlled && IsGrounded)
            {
                VelocityX *= 0.85; 
                if (Math.Abs(VelocityX) < 0.1)
                {
                    VelocityX = 0.0;
                }
            }

            X += VelocityX;

            // Ceiling Collision
            if (EnablePhysics && Y <= ScreenTop)
            {
                Y = ScreenTop;
                VelocityY = -VelocityY * Bounciness;
            }

            // Left Wall
            if (EnablePhysics && X <= ScreenLeft)
            {
                X = ScreenLeft;
                VelocityX = -VelocityX * Bounciness;
                if (Math.Abs(VelocityX) < 1.0) VelocityX = 2.0;
                currentAiState = 1;
            }

            // Right Wall
            if (EnablePhysics && X + currentWidth >= ScreenWidth)
            {
                X = ScreenWidth - currentWidth;
                VelocityX = -VelocityX * Bounciness;
                if (Math.Abs(VelocityX) < 1.0) VelocityX = -2.0;
                currentAiState = 0;
            }
        }
    }
}