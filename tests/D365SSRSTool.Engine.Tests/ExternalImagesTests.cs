using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Xml.Linq;
using D365SSRSTool.Engine.Preview;
using Xunit;

namespace D365SSRSTool.Engine.Tests
{
    /// <summary>Images at an address in the preview: fetched, and a server that does not answer waited for once.</summary>
    public sealed class ExternalImagesTests
    {
        private static readonly XNamespace Ns = ServerRdl.Ns;

        private static XElement Image(string address) =>
            new XElement(Ns + "Image", new XAttribute("Name", "Logo"),
                new XElement(Ns + "Source", "External"), new XElement(Ns + "Value", address), new XElement(Ns + "Sizing", "Fit"),
                new XElement(Ns + "Top", "0in"), new XElement(Ns + "Left", "0in"), new XElement(Ns + "Height", "1in"), new XElement(Ns + "Width", "1in"),
                new XElement(Ns + "Style"));

        private static RenderResult Render(string address) =>
            PreviewRenderer.Render(PreviewRdl.Build(ServerRdl.Report(ServerRdl.Parts(), Image(address)), label => null,
                                                    new ReportServerSteps(edt => null, (table, field) => null, CultureInfo.InvariantCulture)), 1);

        [Fact]
        public void An_image_at_an_address_is_shown_and_a_wrong_address_only_warns()
        {
            string file = Path.Combine(Path.GetTempPath(), $"external-image-{Guid.NewGuid():N}.png");
            try
            {
                using (var red = new Bitmap(10, 10))
                {
                    using (Graphics graphics = Graphics.FromImage(red)) graphics.Clear(Color.Red);
                    red.Save(file, ImageFormat.Png);
                }
                using (var page = new Bitmap(new MemoryStream(Render(new Uri(file).AbsoluteUri).FirstPagePng)))
                    Assert.Equal(Color.Red.ToArgb(), page.GetPixel(48, 48).ToArgb());       // the middle of 1in at 96 dpi
            }
            finally
            {
                File.Delete(file);
            }
            Assert.Contains(Render("logo.png").Warnings, w => w.Contains("rsInvalidImageReference"));
        }

        [Fact]
        public void A_server_that_does_not_answer_is_waited_for_once_and_only_while_rendering()
        {
            var silent = new TcpListener(IPAddress.Loopback, 0);                           // connects, never answers
            silent.Start();
            try
            {
                string server = $"127.0.0.1:{((IPEndPoint)silent.LocalEndpoint).Port}";
                using (ExternalImages limit = ExternalImages.Limit(TimeSpan.FromMilliseconds(300)))
                {
                    Assert.Equal(WebExceptionStatus.RequestCanceled, Ask($"http://{server}/a.png"));
                    Assert.Equal(new[] { server }, limit.Silent);
                    var watch = Stopwatch.StartNew();
                    Assert.Equal(WebExceptionStatus.RequestCanceled, Ask($"http://{server}/b.png"));
                    Assert.True(watch.ElapsedMilliseconds < 200, $"{watch.ElapsedMilliseconds} ms");
                }
                Assert.Equal(WebExceptionStatus.Timeout, Ask($"http://{server}/c.png", 600));   // past the limit: its own timeout
            }
            finally
            {
                silent.Stop();
            }
        }

        private static WebExceptionStatus Ask(string address, int timeout = 30000)
        {
            WebRequest request = WebRequest.Create(address);
            request.Timeout = timeout;
            return Assert.Throws<WebException>(() => request.GetResponse()).Status;
        }
    }
}
