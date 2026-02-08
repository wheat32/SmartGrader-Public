using Microsoft.AspNetCore.Components;
using MySql.Data.MySqlClient;
using SmartGrader.Utils;
using System.Diagnostics;
using System.Text.RegularExpressions;
using static SmartGrader.Utils.UploadHelper;

namespace SmartGrader.Components.Pages.SQLGrader
{
    public partial class StudentSubmission : ComponentBase
    {
        [Inject]
        private SQLParserHelper? SQLParserHelper { get; set; }

        [Inject]
        private UploadHelper? UploadHelper { get; set; }

        [Parameter, EditorRequired]
        public List<QueryWrapper> AnswerKeyQueries { get; set; } = null!;

        [Parameter, EditorRequired]
        public DatabaseHelper? DbHelper { get; set; }

        [Parameter, EditorRequired]
        public List<(int queryNumber, String comment)> Comments { get; set; } = null!;

        [Parameter, EditorRequired]
        public List<(int queryNumber, String status)> CorrectStatus { get; set; } = null!;

        private String StudentAnswerText { get; set; } = String.Empty;
        private List<QueryWrapper> StudentAnswerQueries { get; set; } = [];

        #region Individual answers
        private List<QueryWrapper.QueryBuilder> IndividualAnswers { get; set; } = [];
        #endregion

        private List<QueryResult> StudentAnswerResults { get; set; } = [];
        private String ErrorText { get; set; } = String.Empty;

        [Parameter, EditorRequired]
        public EventCallback<(List<QueryWrapper> studentQueries,
            List<QueryResult> studentQueryResults,
            List<(int, String)> comments,
            List<(int, String)> commentStatus)> StudentAnswersFinishedParse
        { get; set; }

        private async Task ParseStudentAnswerText()
        {
            StudentAnswerQueries.Clear();
            StudentAnswerResults.Clear();
            CorrectStatus.Clear();
            Comments.Clear();
            StudentAnswerQueries = SQLParserHelper!.ParseQueries(StudentAnswerText);
            StudentAnswerText = String.Empty;
            StateHasChanged();
            await RunStudentAnswerQueries();
            await InvokeAsync(async () =>
            {
                await StudentAnswersFinishedParse.InvokeAsync(
                    (StudentAnswerQueries,
                    StudentAnswerResults,
                    Comments,
                    CorrectStatus));
            });
        }

        private async Task RunStudentAnswerQueries()
        {
            Console.WriteLine("Running student answer queries...");
            for (int sqn = AnswerKeyQueries.Min(x => x.ProblemNumber); sqn <= AnswerKeyQueries.Max(x => x.ProblemNumber); sqn++)
            {
                QueryWrapper answerQuery = AnswerKeyQueries.First(x => x.ProblemNumber == sqn);

                // If the student did not provide an answer, skip the query
                if (StudentAnswerQueries.Any(x => x.ProblemNumber == sqn) == false)
                {
                    Comments.Add((sqn, "No answer provided."));
                    CorrectStatus.Add((sqn, "incorrect"));
                }
                else
                {
                    QueryWrapper studentQuery = StudentAnswerQueries.First(x => x.ProblemNumber == sqn);

                    try
                    {
                        if (String.IsNullOrWhiteSpace(studentQuery.Query) == false)
                        {
                            QueryResult result = await DbHelper!.ExecuteQuery(answerQuery.Database, studentQuery.Query);
                            result.QueryNum = studentQuery.ProblemNumber;
                            StudentAnswerResults.Add(result);

                            if (result.ResultType == QueryResultType.Error)
                            {
                                if (result.Result is String s)
                                {
                                    Comments.Add((sqn, s));
                                }
                                
                                CorrectStatus.Add((sqn, "incorrect"));
                            }
                        }
                        else
                        {
                            Comments.Add((sqn, "No answer provided."));
                            CorrectStatus.Add((sqn, "incorrect"));
                        }
                    }
                    catch (MySqlException e)
                    {
                        Console.Error.WriteLine(e.Message);
                        studentQuery.AppendLineToErrorMessage(e.Message);
                    }
                    catch (Exception e)
                    {
#if DEBUG
                        Console.Error.WriteLine(e.Message);
                        Debugger.Break();
#endif
                    }
                    //StateHasChanged();
                }
            }

            await DbHelper!.Cleanup();
            Console.WriteLine("Done running student answer queries.");
        }

        private async Task LoadFiles()
        {
            StudentAnswerText = String.Empty;

            try
            {
                List<FileData>? files = await UploadHelper!.LoadFiles();

                if (files == null)
                {
                    ErrorText = "No usable files found in upload.";
                    return;
                }

                foreach (FileData file in files)
                {
                    // Create a string with only the numbers in the file name
                    String numCharsOnly = new String(file.FileName.Where(Char.IsNumber).ToArray());

                    // If the file name is a number
                    if (int.TryParse(numCharsOnly, out int queryNumber))
                    {
                        if (Char.IsNumber(file.FileContents
                            .Replace(Environment.NewLine, String.Empty)
                            .Replace(" ", String.Empty)[0]) == false)
                        {
                            file.FileContents = numCharsOnly + Environment.NewLine + file.FileContents;
                        }
                    }

                    // Define a regular expression pattern to match \n not preceded by \r
                    String pattern = @"(?<!\r)\n";

                    // Replace \n with Environment.NewLine using the regular expression
                    file.FileContents = Regex.Replace(file.FileContents, pattern, Environment.NewLine);

                    StudentAnswerText += file.FileContents + Environment.NewLine;
                }

                ErrorText = String.Empty;
                await ParseStudentAnswerText();
            }
            catch (Exception e)
            {
#if DEBUG
                Console.Error.WriteLine(e.Message);
                Debugger.Break();
#endif

                ErrorText = e.Message;
            }
        }

        #region Individual answers

        private void SetupIndividualAnswers()
        {
            IndividualAnswers.Clear();

            foreach (QueryWrapper answer in AnswerKeyQueries)
            {
                IndividualAnswers.Add(new QueryWrapper.QueryBuilder());
                IndividualAnswers[^1].ProblemNumber = answer.ProblemNumber;
                IndividualAnswers[^1].Database = answer.Database;
                IndividualAnswers[^1].Editing = true;
            }
        }

        private bool CanQueryBeSaved(QueryWrapper.QueryBuilder query)
        {
            return String.IsNullOrWhiteSpace(query.Query) == false
                && String.IsNullOrWhiteSpace(query.Database) == false
                && query.ProblemNumber >= 0
                && query.Points >= 0;
        }

        private void AddNewAttribute(QueryWrapper.QueryBuilder query)
        {
            query.AdditionalAttributes ??= [];
            query.AdditionalAttributes.Add(String.Empty);
        }

        private void CancelIndividualAnswer(QueryWrapper.QueryBuilder query)
        {
            query.Query = String.Empty;
            query.AdditionalAttributes = null;
        }

        private void DeleteIndividualAnswer(QueryWrapper.QueryBuilder query)
        {
            query = new QueryWrapper.QueryBuilder();
        }

        private async Task CompleteIndividualAnswers()
        {
            // Should not need to parse the queries as they were added manually
            StudentAnswerQueries.Clear();
            StudentAnswerResults.Clear();
            CorrectStatus.Clear();
            Comments.Clear();

            foreach (QueryWrapper.QueryBuilder query in IndividualAnswers)
            {
                QueryWrapper newQuery = new QueryWrapper(query.Database, query.Query, query.AdditionalAttributes)
                {
                    ProblemNumber = query.ProblemNumber,
                    Points = query.Points
                };

                #region Query check
                if (query.Query.Trim().EndsWith(';') == false)
                {
                    newQuery.AppendLineToErrorMessage("Query does not end with a semi-colon.");
                }

                //Contains more than one semi-colon?
                if (query.Query.Count(x => x == ';') > 1)
                {
                    newQuery.AppendLineToErrorMessage("Query has multiple semi-colons.");
                }
                #endregion

                StudentAnswerQueries.Add(newQuery);
            }

            await RunStudentAnswerQueries();

            await InvokeAsync(async () =>
            {
                await StudentAnswersFinishedParse.InvokeAsync(
                    (StudentAnswerQueries,
                    StudentAnswerResults,
                    Comments,
                    CorrectStatus));
            });
        }
        #endregion
    }
}
