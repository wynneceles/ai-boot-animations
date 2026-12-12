using System;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using AIBootAnimations.Utils;

namespace AIBootAnimations
{
    // ───────────────────────── 背景适配：去背景 + 调色（只用于循环背景）─────────────────────────
    /// 循环背景的像素着色器：源码 src\ContrastBackground.hlsl，编译好的字节码作为资源嵌在程序里。
    /// 普通半透明会把整块星空也叠上去：浅色界面被压出一层灰、深色界面被提亮，文字对比度跟着下降。
    /// 这里在原样画面上按亮度把星空抠成透明，只留人物和光效，再加饱和、加对比；
    /// 浅色界面把中间调压深一点，深色界面提亮一点。Mix = 0 时原样输出，和原版完全一样。
    public class ContrastEffect : ShaderEffect
    {
        static PixelShader shader;
        static bool tried;

        public static PixelShader Shader
        {
            get
            {
                if (!tried)
                {
                    tried = true;
                    try
                    {
                        var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("ContrastBackground.ps");
                        if (st != null)
                        {
                            shader = new PixelShader();
                            shader.SetStreamSource(st);
                        }
                        else Log.W("没找到对比度着色器，循环背景用普通半透明");
                    }
                    catch (Exception ex)
                    {
                        shader = null;
                        Log.W("对比度着色器载入失败，循环背景用普通半透明：" + ex.Message);
                    }
                }

                return shader;
            }
        }

        public static readonly DependencyProperty InputProperty =
            ShaderEffect.RegisterPixelShaderSamplerProperty("Input", typeof(ContrastEffect), 0);
        public static readonly DependencyProperty MixProperty =
            DependencyProperty.Register("Mix", typeof(double), typeof(ContrastEffect), new UIPropertyMetadata(0.0, PixelShaderConstantCallback(0)));
        public static readonly DependencyProperty LightProperty =
            DependencyProperty.Register("Light", typeof(double), typeof(ContrastEffect), new UIPropertyMetadata(1.0, PixelShaderConstantCallback(1)));
        public static readonly DependencyProperty KeyLoProperty =
            DependencyProperty.Register("KeyLo", typeof(double), typeof(ContrastEffect), new UIPropertyMetadata(0.08, PixelShaderConstantCallback(2)));
        public static readonly DependencyProperty KeyHiProperty =
            DependencyProperty.Register("KeyHi", typeof(double), typeof(ContrastEffect), new UIPropertyMetadata(0.20, PixelShaderConstantCallback(3)));

        public ContrastEffect()
        {
            PixelShader = Shader;
            UpdateShaderValue(InputProperty);
            UpdateShaderValue(MixProperty);
            UpdateShaderValue(LightProperty);
            UpdateShaderValue(KeyLoProperty);
            UpdateShaderValue(KeyHiProperty);
        }

        public Brush Input
        {
            get { return (Brush)GetValue(InputProperty); }
            set { SetValue(InputProperty, value); }
        }

        public double Mix
        {
            get { return (double)GetValue(MixProperty); }
            set { SetValue(MixProperty, value); }
        }

        public double Light
        {
            get { return (double)GetValue(LightProperty); }
            set { SetValue(LightProperty, value); }
        }

        public double KeyLo
        {
            get { return (double)GetValue(KeyLoProperty); }
            set { SetValue(KeyLoProperty, value); }
        }

        public double KeyHi
        {
            get { return (double)GetValue(KeyHiProperty); }
            set { SetValue(KeyHiProperty, value); }
        }
    }
}
