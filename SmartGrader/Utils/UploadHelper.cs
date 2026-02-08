using AODL.Document.Content;
using AODL.Document.Content.Text;
using AODL.Document.Content.Text.TextControl;
using AODL.Document.TextDocuments;
using Microsoft.AspNetCore.Components.Forms;
using NPOI.XWPF.UserModel;
using SharpCompress.Archives;
using System.Text;
using System.Xml;
using AODL.Document.Content.Text.Indexes;

namespace SmartGrader.Utils
{
    public class UploadHelper
    {
        public class FileData
        {
            public String StudentName { get; set; } = String.Empty;
            public String FileName { get; set; } = String.Empty;
            public String FileExtension { get; set; } = String.Empty;
            public String FileContents { get; set; } = String.Empty;
        }

        private IWebHostEnvironment Environment { get; init; }
        private const ushort MAX_ALLOWED_FILES = 100;

        public readonly String[] allowedNonPlainExtensions = [".docx", ".doc", ".odt"];
        public readonly String[] allowedPlainExtensions = [".txt", ".sql"];
        public readonly String[] allowedArchiveExtensions = [".zip", ".rar", ".7z", ".tar.gz", ".gz"];

        private List<IBrowserFile> BrowserFiles { get; set; } = [];

        public UploadHelper(IWebHostEnvironment environment)
        {
            Environment = environment;
        }

        public void SetFileReferences(InputFileChangeEventArgs e)
        {
            if (e.FileCount == 0) return;

            BrowserFiles.Clear();
            BrowserFiles.AddRange(e.GetMultipleFiles(MAX_ALLOWED_FILES));
        }

        public void SetFileReferences(List<IBrowserFile> files)
        {
            if (files.Count == 0) return;

            BrowserFiles.Clear();
            BrowserFiles.AddRange(files);
        }

        public void SetFileReference(IBrowserFile file)
        {
            if (file == null) return;

            BrowserFiles.Clear();
            BrowserFiles.Add(file);
        }

        public async Task<List<FileData>?> LoadFiles()
        {
            if (BrowserFiles.Count == 0) return null;

            String studentName = String.Empty;
            List<String> fileUploadPaths = [];
            List<String> fileOriginalNames = [];
            List<FileData> fileContents = [];

            foreach (IBrowserFile file in BrowserFiles)
            {
                if (file == null) return null;

                String trustedFileName = Path.GetRandomFileName();
                String path = Path.Combine(Environment!.ContentRootPath,
                    Environment.EnvironmentName, "unsafe_uploads", trustedFileName);

                if (Directory.Exists(Path.Combine(Environment!.ContentRootPath,
                    Environment.EnvironmentName, "unsafe_uploads")) == false)
                {
                    Directory.CreateDirectory(Path.Combine(Environment!.ContentRootPath,
                            Environment.EnvironmentName, "unsafe_uploads"));
                }

                // Open the file stream
                using (FileStream fs = new(path, FileMode.Create))
                {
                    // Copy the file stream
                    await file.OpenReadStream().CopyToAsync(fs);
                }

                // Check if it is an archive extension
                if (allowedArchiveExtensions.Any(x => file.Name.EndsWith(x)))
                {
                    String[] parts = file.Name.Split("_");
                    if (parts.Length == 4)
                    {
                        studentName = parts[0];
                    }

                    // Extract the archive
                    using (IArchive archive = ArchiveFactory.Open(path))
                    {
                        foreach (IArchiveEntry entry in archive.Entries)
                        {
                            if (entry.IsDirectory == false)
                            {
                                trustedFileName = Path.GetRandomFileName();
                                String entryPath = Path.Combine(Environment!.ContentRootPath,
                                    Environment.EnvironmentName, "unsafe_uploads",
                                    trustedFileName);

                                entry.WriteToFile(entryPath);
                                fileUploadPaths.Add(entryPath);
                                fileOriginalNames.Add(Path.GetFileName(entry.Key!));
                            }
                        }
                    }

                    // Delete the archive
                    File.Delete(path);
                }
                else
                {
                    fileUploadPaths.Add(path);
                    fileOriginalNames.Add(file.Name);
                }
            }

            for(int i = 0; i < fileUploadPaths.Count; i++)
            {
                String fileName = fileOriginalNames[i];
                String path = fileUploadPaths[i];

                if (allowedNonPlainExtensions.Any(x => fileName.EndsWith(x)))
                {
                    String fileText = String.Empty;
                    if (Path.GetExtension(fileName).Equals(".docx", StringComparison.OrdinalIgnoreCase))
                    {
                        // For DOCX files
                        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                        {
                            XWPFDocument doc = new XWPFDocument(fs);
                            fileText = String.Join(System.Environment.NewLine, doc.Paragraphs.Select(p => p.ParagraphText));
                        }
                    }
                    else if (Path.GetExtension(fileName).Equals(".doc", StringComparison.OrdinalIgnoreCase))
                    {
                        // For DOC files
                        throw new NotImplementedException("Need to add .doc support still.");
                    }
                    #region .odt files
                    else if (Path.GetExtension(fileName).Equals(".odt", StringComparison.OrdinalIgnoreCase))
                    {
                        // Copy the file to end in .odt
                        File.Copy(path, path + ".odt");
                        
                        TextDocument doc = new TextDocument();
                        doc.Load(path + ".odt");

                        // Read all text (including list values) from the doc
                        StringBuilder fileBuilder = new StringBuilder();
                        int listCount = 1;

                        // Iterate through all the content sections of the document
                        foreach (var content in doc.Content)
                        {
                            if (content is Paragraph paragraph)
                            {
                                if (paragraph.TextContent.Count == 0)
                                {
                                    fileBuilder.Append(System.Environment.NewLine);
                                    continue;
                                }

                                foreach (var simpleContent in paragraph.TextContent)
                                {
                                    if (simpleContent is TabStop)
                                    {
                                        fileBuilder.Append('\t');
                                    }
                                    else if (simpleContent is LineBreak)
                                    {
                                        fileBuilder.Append(System.Environment.NewLine);
                                    }
                                    else if (simpleContent is WhiteSpace ws)
                                    {
                                        fileBuilder.Append(new String(' ', int.Parse(ws.Count)));
                                    }
                                    else if (simpleContent is IText simpleText)
                                    {
                                        if (String.IsNullOrEmpty(simpleText.Text)
                                        && fileBuilder[^1] != ' ')
                                        {
                                            fileBuilder.Append(' ');
                                        }
                                        else
                                        {
                                            fileBuilder.Append(simpleText.Text);
                                        }
                                    }
                                }
                                
                                fileBuilder.Append(System.Environment.NewLine);
                            }
                            else if(content is List list)
                            {
                                IterateThroughODTList(list, fileBuilder, ref listCount);
                            }
                        }

                        File.Delete(path + ".odt");

                        fileText = fileBuilder.ToString();
                    }
                    #endregion

                    fileContents.Add(new FileData
                    {
                        FileName = fileName,
                        FileExtension = Path.GetExtension(fileName),
                        FileContents = fileText
                    });
                }
                else if (allowedPlainExtensions.Any(x => fileName.EndsWith(x, StringComparison.OrdinalIgnoreCase)))
                {
                    fileContents.Add(new FileData
                    {
                        FileName = fileName,
                        FileExtension = Path.GetExtension(fileName),
                        FileContents = await File.ReadAllTextAsync(path)
                    });
                }

                // Files from Canvas are usually in the format "studentname"_"assignmentname"_"assignmentnumber"_"filename"."extension"
                // We can use this to extract the student name

                String[] parts = fileName.Split("_");
                if (parts.Length == 4 || parts.Length == 5) // 5 because Canvas adds LATE
                {
                    fileContents[^1].StudentName = parts[0];
                    fileContents[^1].FileName = String.Join(String.Empty, parts[^1..]).Split('.')[0];
                }
                else if(String.IsNullOrWhiteSpace(studentName))
                {
                    fileContents[^1].StudentName = studentName;
                }    
            }
            
            // Delete all of the files
            foreach (String file in fileUploadPaths)
            {
                File.Delete(file);
            }

            return fileContents;
        }

        private void IterateThroughODTList(List list, StringBuilder sb, ref int listCount)
        {
            if (list.Content.Count == 0) return;

            if (list.Content.Count == 1 && list.Content[0] is UnknownContent uc)
            {
                if (String.IsNullOrWhiteSpace(uc.Node.InnerText)) return;

                foreach (XmlElement xe in uc.Node)
                {
                    if (String.IsNullOrWhiteSpace(xe.InnerText)) continue;

                    sb.Append($"{xe.InnerText}{System.Environment.NewLine}");
                }

                return;
            }

            foreach (var listItem in list.Content)
            {
                if (listItem is ListItem listContent)
                {
                    sb.Append($"{listCount++}{System.Environment.NewLine}");

                    foreach (var c in listContent.Content)
                    {
                        if (c is Paragraph listPara)
                        {
                            foreach (var simpleContent in listPara.TextContent)
                            {
                                if (simpleContent is TabStop)
                                {
                                    sb.Append('\t');
                                }
                                else if (simpleContent is LineBreak)
                                {
                                    sb.Append(System.Environment.NewLine);
                                }
                                else if (simpleContent is WhiteSpace ws)
                                {
                                    sb.Append(new String(' ', int.Parse(ws.Count)));
                                }
                                else if(simpleContent is Bookmark) continue;
                                else if (simpleContent is IText simpleText)
                                {
                                    if (String.IsNullOrEmpty(simpleText.Text)
                                        && sb[^1] != ' ')
                                    {
                                        sb.Append(' ');
                                    }
                                    else
                                    {
                                        sb.Append(simpleText.Text);
                                    }
                                }
                            }

                            sb.Append(System.Environment.NewLine);
                        }
                        else if (c is List l)
                        {
                            // Recursively iterate through the list
                            IterateThroughODTList(l, sb, ref listCount);
                        }
                    }
                }
                else if (listItem is UnknownContent)
                {
                    continue;
                }
            }

            sb.Append(System.Environment.NewLine);
        }
    }    
}
