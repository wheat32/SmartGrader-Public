using Microsoft.AspNetCore.Components;
using SmartGrader.Utils;
using System.Data;
using System.Text.RegularExpressions;

namespace SmartGrader.Components.Pages.SQLGrader
{
    public partial class Index : ComponentBase
    {
        [Inject]
        private QueryChecker? QueryChecker { get; set; }

        private DatabaseHelper? dbHelper;
        private List<QueryWrapper> AnswerKeyQueries { get; set; } = [];
        private List<QueryResult> AnswerKeyResults { get; set; } = [];

        private List<QueryWrapper> StudentAnswerQueries { get; set; } = [];
        private List<QueryResult> StudentAnswerResults { get; set; } = [];
        private List<(int queryNumber, String comment)> Comments { get; set; } = [];
        private List<(int queryNumber, String status)> CorrectStatus { get; set; } = [];
        private int FilterBy { get; set; } = 0;

        private QueryWrapper.QueryBuilder QueryEditing { get; set; } = new QueryWrapper.QueryBuilder();
        private bool QueryEditingIsAnswer { get; set; } = false;

        private bool CheckingAnswers = false;
        private bool HaltCheckingAnswers = false;

        private void Disconnect()
        {
            dbHelper = null;
            AnswerKeyQueries.Clear();
            AnswerKeyResults.Clear();
            StudentAnswerQueries.Clear();
            StudentAnswerResults.Clear();
            Comments.Clear();
            CorrectStatus.Clear();
            FilterBy = 0;
        }

        private void AnswerKeyFinishParse((List<QueryWrapper>, List<QueryResult>) q)
        {
            AnswerKeyQueries = q.Item1;
            AnswerKeyResults = q.Item2;
            StudentAnswerQueries.Clear();
            StudentAnswerResults.Clear();
            CorrectStatus.Clear();
            Comments.Clear();
            FilterBy = 0;
        }

        private async Task StudentAnswersFinishParse((List<QueryWrapper> studentQueries,
            List<QueryResult> studentQueryResults,
            List<(int, String)> comments,
            List<(int, String)> commentStatus) s)
        {
            StudentAnswerQueries = s.studentQueries;
            StudentAnswerResults = s.studentQueryResults;
            Comments = s.comments;
            CorrectStatus = s.commentStatus;
            FilterBy = 0;
            StateHasChanged();

            // If any checks are happening, interrupt them and wait for them to finish
            if (CheckingAnswers)
            {
                HaltCheckingAnswers = true;

                // Wait for CheckingAnswers to go back to false
                while (CheckingAnswers)
                {
                    await Task.Delay(100);
                }
            }

            await Task.Run(() => CheckAnswers());
        }

        private async Task CheckAnswers()
        {
            CheckingAnswers = true;

            for (int sqn = StudentAnswerQueries.Min(x => x.ProblemNumber); sqn <= StudentAnswerQueries.Max(x => x.ProblemNumber); sqn++)
            {
                if(HaltCheckingAnswers)
                {
                    break;
                }

                QueryWrapper? answer = AnswerKeyQueries.FirstOrDefault(x => x.ProblemNumber == sqn);
                QueryWrapper? student = StudentAnswerQueries.FirstOrDefault(x => x.ProblemNumber == sqn);

                await CheckAnswers(answer, student, sqn);

                await InvokeAsync(StateHasChanged);
            }

            HaltCheckingAnswers = false;
            CheckingAnswers = false;
        }

        private async Task CheckAnswers(QueryWrapper? answer, QueryWrapper? student, int sqn)
        {
            if (answer == null) return;

            if (student == null)
            {
                Comments.Add((sqn, "No query was provided."));
                CorrectStatus.Add((sqn, "incorrect"));
            }
            else
            {
                QueryResult answerResult = AnswerKeyResults.First(x => x.QueryNum == sqn);
                QueryResult? studentResult = StudentAnswerResults.FirstOrDefault(x => x.QueryNum == sqn);

                if (studentResult == null)
                {
                    if (String.IsNullOrEmpty(student.ErrorMessage) == false)
                    {
                        Comments.Add((sqn, student.ErrorMessage));
                        CorrectStatus.Add((sqn, "incorrect"));
                    }
                    else
                    {
                        Comments.Add((sqn, "Error processing query."));
                        CorrectStatus.Add((sqn, "incorrect"));
                    }
                }
                else
                {
                    (String comment, String correctStatus) = await QueryChecker!.CheckAnswers(answer, student, answerResult, studentResult);

                    Comments.Add((sqn, comment));
                    CorrectStatus.Add((sqn, correctStatus));
                }

                if (CorrectStatus[^1].status.Equals("correct"))
                {
                    student.Points = answer.Points;
                }
                else
                {
                    student.Points = 0;
                }
            }
        }

        #region Edit query

        private void EditQuery(QueryWrapper? query, QueryWrapper? answerQuery = null)
        {
            QueryEditing = query != null ? new QueryWrapper.QueryBuilder(query)
                           : new QueryWrapper.QueryBuilder();

            if (answerQuery != null)
            {
                QueryEditing.ProblemNumber = answerQuery.ProblemNumber;
                QueryEditing.Points = answerQuery.Points;
                QueryEditing.Database = answerQuery.Database;
            }

            QueryEditingIsAnswer = answerQuery == null;
        }

        private bool CanEditingQueryBeSaved()
        {
            return String.IsNullOrWhiteSpace(QueryEditing.Query) == false
                && String.IsNullOrWhiteSpace(QueryEditing.Database) == false
                && QueryEditing.ProblemNumber >= 0
                && QueryEditing.Points >= 0;
        }

        private void AddNewAttributeToEditingQuery()
        {
            QueryEditing.AdditionalAttributes ??= [];
            QueryEditing.AdditionalAttributes.Add(String.Empty);
        }

        private async Task CompleteIndividualAnswers()
        {
            // If any checks are happening, interrupt them and wait for them to finish
            if (CheckingAnswers)
            {
                HaltCheckingAnswers = true;

                // Wait for CheckingAnswers to go back to false
                while (CheckingAnswers)
                {
                    await Task.Delay(100);
                }
            }

            QueryWrapper newQuery = new QueryWrapper(QueryEditing.Database, QueryEditing.Query, QueryEditing.AdditionalAttributes)
            {
                ProblemNumber = QueryEditing.ProblemNumber,
                Points = QueryEditing.Points
            };

            // Is there an answer with the same query number?
            QueryWrapper? existingQuery;

            if (QueryEditingIsAnswer)
            {
                existingQuery = AnswerKeyQueries.FirstOrDefault(x => x.ProblemNumber == newQuery.ProblemNumber);

                if (existingQuery != null)
                {
                    AnswerKeyQueries.Remove(existingQuery);
                }

                AnswerKeyQueries.Add(newQuery);
                AnswerKeyResults.Clear();
            }
            else
            {
                existingQuery = StudentAnswerQueries.FirstOrDefault(x => x.ProblemNumber == newQuery.ProblemNumber);

                if (existingQuery != null)
                {
                    StudentAnswerQueries.Remove(existingQuery);
                }

                StudentAnswerQueries.Add(newQuery);
                StudentAnswerResults.Clear();
            }

            AnswerKeyQueries = AnswerKeyQueries.OrderBy(q => q.ProblemNumber).ToList();
            StudentAnswerQueries = StudentAnswerQueries.OrderBy(q => q.ProblemNumber).ToList();

            try
            {
                // All queries must be ran again because the edited query may
                //  be dependent on an earlier query
                foreach (QueryWrapper query in QueryEditingIsAnswer ? AnswerKeyQueries : StudentAnswerQueries)
                {
                    try
                    {
                        String database = AnswerKeyQueries.First(x => x.ProblemNumber == query.ProblemNumber).Database;

                        QueryResult result = await dbHelper!.ExecuteQuery(database, query.Query);
                        result.QueryNum = query.ProblemNumber;
                        if (QueryEditingIsAnswer)
                        {
                            AnswerKeyResults.Add(result);
                        }
                        else
                        {
                            StudentAnswerResults.Add(result);
                        }
                    }
                    catch (Exception e)
                    {
                        Console.Error.WriteLine(e.Message);
                        query.AppendLineToErrorMessage(e.Message);
                    }
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                newQuery.AppendLineToErrorMessage(e.Message);
            }

            await dbHelper!.Cleanup();

            if (StudentAnswerQueries.Count > 0)
            {
                QueryWrapper? answerQuery = AnswerKeyQueries.FirstOrDefault(x => x.ProblemNumber == newQuery.ProblemNumber);
                QueryWrapper? studentQuery = StudentAnswerQueries.FirstOrDefault(x => x.ProblemNumber == newQuery.ProblemNumber);

                await InvokeAsync(StateHasChanged);

                Comments.Clear();
                CorrectStatus.Clear();
                await CheckAnswers(); // TODO optimize this
            }

            await InvokeAsync(StateHasChanged);
        }

        private void CancelIndividualAnswers()
        {
            QueryEditing = new QueryWrapper.QueryBuilder();
        }

        #endregion

        private (MarkupString customComment, MarkupString? aiThinking, MarkupString aiComment, String? canvasComment) GetComments(String comment, String? correctStatus)
        {
            String customComment;
            String? aiThinking = null;
            String aiComment = String.Empty;
            String? canvasComment = null;
            
            int startThinking = 0;
            if (comment!.Contains("<think>"))
            {
                int endThinking = comment!.IndexOf("</think>", StringComparison.OrdinalIgnoreCase) + 8;
                startThinking = comment!.IndexOf("<think>", StringComparison.OrdinalIgnoreCase) + 7;
                String thinking = SanitizeStringForDisplay(comment![startThinking..endThinking]);

                customComment = SanitizeStringForDisplay(comment![..startThinking]);
                aiThinking = SanitizeStringForDisplay(thinking);
                
                // Cap aiComment to 2048 characters
                if (comment![endThinking..].Length > 2048)
                {
                    aiComment = SanitizeStringForDisplay(comment![endThinking..].Substring(0, 2048));
                }
                else
                {
                    aiComment = SanitizeStringForDisplay(comment![endThinking..]);
                }
            }
            else
            {
                customComment = comment;
            }

            if (String.IsNullOrWhiteSpace(correctStatus) == false && comment.Length > 10)
            {
                // If there is text before the AI Feedback tag, we want to
                // 7 because that is the length of the tag as calculated earlier
                if (startThinking > 7)
                {
                    canvasComment = comment![..startThinking].Replace(Environment.NewLine, " ");
                }
                // If there is no text before the AI Feedback tag, we want to
                //  the text after the tag
                else if(String.IsNullOrWhiteSpace(aiComment) == false)
                {
                    const int aiFeedbackLength = 12;
                    canvasComment = comment.Substring(comment.LastIndexOf("AI Feedback:", StringComparison.OrdinalIgnoreCase) + aiFeedbackLength)
                        .Replace(Environment.NewLine, " ");
                }
                // There was no AI feedback
                else
                {
                    canvasComment = comment;
                }

                canvasComment = canvasComment.Replace("<br />", " ")
                    .Replace("<br>", " ")
                    .Replace("Results do not match.", String.Empty, StringComparison.OrdinalIgnoreCase)
                    .Replace("Results match.", String.Empty, StringComparison.OrdinalIgnoreCase)
                    .Replace("<strong style=\"color: red;\">", String.Empty)
                    .Replace("</strong>", String.Empty);
                canvasComment = Regex.Replace(canvasComment, @"<[^>]{0,4}>", String.Empty);
                canvasComment = SanitizeStringForDisplay(canvasComment);
            }
            
            return ((MarkupString)customComment, aiThinking == null ? null : (MarkupString)aiThinking, (MarkupString)aiComment, canvasComment);
        }

        private String SanitizeStringForDisplay(String str)
        { 
            str = str.Replace(Environment.NewLine, "<br />")
                .Replace("\n", "<br />")
                .Replace("<br>", "<br />")
                .Replace("<think>", String.Empty)
                .Replace("</think>", String.Empty)
                .Replace("  ", " ")
                .Trim();
            
            if (str.Length > 0 
                && str.Replace("<br />", String.Empty)
                    .Replace("</i>", String.Empty)
                    .Replace("<strong>", String.Empty)
                    .Replace("</strong>", String.Empty).TrimEnd()[^1] != '.')
            {
                str += ".";
            }

            return str;
        }
    }
}
