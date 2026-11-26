using NUnit.Framework;
using PsdParser.AdditionalLayerInformations;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace PsdParser.Test
{
    public class PsdFileTest
    {

        [Test]
        public void OpenFile()
        {
            foreach (var file in GetPsdFiles())
            {
                using var psd = new PsdFile(file);
            }
            Assert.Pass();
        }


        [Test]
        public void ParseLayer()
        {
            foreach(var file in GetPsdFiles())
            {
                var fileName = Path.GetFileName(file).Replace(".","_");

                using var psd = new PsdFile(file);
                var layers = psd.LayerAndMaskInformationSection.LayerInfo.Items;
                for (int i = 0; i < layers.Length; i++)
                {
                    var (record, image) = layers[i];
                    if (image.Width is 0 || image.Height is 0) continue;
                    var buffer = image.Read();

                    if (!Directory.Exists("outout"))
                        Directory.CreateDirectory("output");

                    var layerName = record.AdditionalLayerInformations.OfType<AdditionalLayerInformations.UnicodeLayerName>().Select(x=>x.Name).FirstOrDefault() ?? record.LayerName;
                    var layerFileName = EscapeFileName($"{fileName}-{layerName}.png");
                    SavePng($"output\\{layerFileName}", buffer, image.Width, image.Height);
                }
            }
        }

        static string EscapeFileName(string fileName)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
                fileName = fileName.Replace(c, '_');
            return fileName;
        }

        public static void SavePng(string filePath, byte[] buffer, int width, int height)
        {
            using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(buffer, 0, data.Scan0, buffer.Length);
            bitmap.UnlockBits(data);
            bitmap.Save(filePath, ImageFormat.Png);
        }

        public static IEnumerable<string> GetPsdFiles()
        {
            var exe = Assembly.GetExecutingAssembly().Location;
            var exeDir = Path.GetDirectoryName(exe);
            if(exeDir is null)
                return Enumerable.Empty<string>();

            var dir = Path.Combine(exeDir, "TestData");
            if(!Directory.Exists(dir))
                return Enumerable.Empty<string>();

            return 
                new[] 
                { 
                    Directory.GetFiles(dir, "*.psd"),
                    Directory.GetFiles(dir, "*.psb")
                }
                .SelectMany(x => x);
        }

        [Test]
        public void ZeroLengthChannel_IsSkippedWithoutShiftingFollowingLayers()
        {
            const int width = 64, height = 32, layerCount = 4;
            var withEmpty = Path.Combine(Path.GetTempPath(), $"psdparser_emptych_{Guid.NewGuid():N}.psd");
            var withoutEmpty = Path.Combine(Path.GetTempPath(), $"psdparser_noemptych_{Guid.NewGuid():N}.psd");
            try
            {
                File.WriteAllBytes(withEmpty, SyntheticPsd.CreateRgb(width, height, layerCount, new HashSet<int> { 1, 2 }));
                File.WriteAllBytes(withoutEmpty, SyntheticPsd.CreateRgb(width, height, layerCount));

                using var psd = new PsdFile(withEmpty);
                using var reference = new PsdFile(withoutEmpty);
                var layers = psd.LayerAndMaskInformationSection.LayerInfo.Items;
                var referenceLayers = reference.LayerAndMaskInformationSection.LayerInfo.Items;

                Assert.That(layers.Length, Is.EqualTo(layerCount));
                foreach (var i in new[] { 1, 2 })
                {
                    Assert.That(layers[i].Image.Width, Is.EqualTo(0));
                    Assert.That(layers[i].Image.Height, Is.EqualTo(0));
                    Assert.That(layers[i].Image.Read(), Is.Empty);
                }
                foreach (var i in new[] { 0, 3 })
                    Assert.That(layers[i].Image.Read(), Is.EqualTo(referenceLayers[i].Image.Read()), $"レイヤー{i}のデコード結果が一致しません");
            }
            finally
            {
                File.Delete(withEmpty);
                File.Delete(withoutEmpty);
            }
        }

        [Test]
        public void ParseLayerGroups()
        {
            foreach (var file in GetPsdFiles())
            {
                using var psd = new PsdFile(file);
                var groups = 
                    psd.LayerAndMaskInformationSection.LayerInfo.Items
                    .Where(x=>x.Record.AdditionalLayerInformations.OfType<SectionDividerSetting>().Any())
                    .Reverse();

                int nest = 0;
                foreach(var group in groups)
                {
                    var sectionDividerSetting = group.Record.AdditionalLayerInformations.OfType<SectionDividerSetting>().First();
                    if(sectionDividerSetting.Type is SectionDividerSetting.LsctType.OpenedFolder or SectionDividerSetting.LsctType.ClosedFolder)
                    {
                        nest++;
                    }
                    else if(sectionDividerSetting.Type is SectionDividerSetting.LsctType.BoundingSectionDivider)
                    {
                        nest--;
                    }
                }
                Assert.AreEqual(0, nest);
            }
        }

    }
}