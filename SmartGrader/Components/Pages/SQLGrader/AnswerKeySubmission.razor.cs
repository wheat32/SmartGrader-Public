using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http.Extensions;
using SmartGrader.Utils;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using static SmartGrader.Utils.UploadHelper;

namespace SmartGrader.Components.Pages.SQLGrader
{
    public partial class AnswerKeySubmission : ComponentBase
    {
        [Inject]
        private SQLParserHelper? SQLParserHelper { get; set; }
        [Inject]
        private UploadHelper? UploadHelper { get; set; }

        [Parameter, EditorRequired]
        public DatabaseHelper? DbHelper { get; set; }

        #region Individual answers
        private List<QueryWrapper.QueryBuilder> IndividualAnswers { get; set; } = [];
        private bool DisableSavingIndividualAnswers => 
            IndividualAnswers.Count == 1 && IndividualAnswers[0].Editing == true;
        #endregion

        private String AnswerKeyText { get; set; } = String.Empty;
        private List<QueryWrapper> AnswerKeyQueries { get; set; } = [];
        private List<QueryResult> AnswerKeyResults { get; set; } = [];
        private String ErrorText { get; set; } = String.Empty;

        [Parameter, EditorRequired]
        public EventCallback<(List<QueryWrapper>, List<QueryResult>)> AnswerKeyFinishedParse { get; set; }

        protected override void OnInitialized()
        {
            base.OnInitialized();
            IndividualAnswers.Add(new QueryWrapper.QueryBuilder());
            IndividualAnswers[0].ProblemNumber = 1;
            IndividualAnswers[0].Editing = true;
        }

        private async Task ParseAnswerKey()
        {
            AnswerKeyQueries.Clear();
            AnswerKeyResults.Clear();
            AnswerKeyQueries = SQLParserHelper!.ParseQueries(AnswerKeyText, answerKey: true);

            if(AnswerKeyQueries.Count == 0)
            {
                ErrorText = "No queries found in answer key.";
                return;
            }

            AnswerKeyText = String.Empty;
            await RunAnswerKeyQueries();
            await InvokeAsync(async () =>
            {
                await AnswerKeyFinishedParse.InvokeAsync((AnswerKeyQueries, AnswerKeyResults));
            });
        }

        private async Task RunAnswerKeyQueries()
        {
            Console.WriteLine("Running answer key queries...");
            foreach (QueryWrapper query in AnswerKeyQueries)
            {
                try
                {
                    QueryResult result = await DbHelper!.ExecuteQuery(query.Database, query.Query);
                    result.QueryNum = query.ProblemNumber;
                    AnswerKeyResults.Add(result);
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine(e.Message);
                    query.AppendLineToErrorMessage(e.Message);
                }
                //StateHasChanged();
            }
            await DbHelper!.Cleanup();
            Console.WriteLine("Done running answer key queries.");
        }

        private async Task LoadFile()
        {
            try
            {
                List<FileData>? files = await UploadHelper!.LoadFiles();

                if (files == null)
                {
                    ErrorText = "No usable files found in upload.";
                    return;
                }

                if(files.Count > 1)
                {
                    ErrorText = "Only one file can be uploaded.";
                    return;
                }

                AnswerKeyText += files[0].FileContents;

                await ParseAnswerKey();
            }
            catch (Exception e)
            {
                ErrorText = e.Message;
            }
        }

        #region Individual answers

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

        private void SaveIndividualAnswer(QueryWrapper.QueryBuilder query)
        {
            query.Editing = false;
            query.Query = query.Query.Trim();
            
            // Remove any empty additional attributes
            query.AdditionalAttributes = query.AdditionalAttributes?.Where(attr => String.IsNullOrWhiteSpace(attr) == false).ToList();

            StateHasChanged();
        }

        private void EditIndividualAnswer(QueryWrapper.QueryBuilder query)
        {
            query.Editing = true;
            StateHasChanged();
        }

        private void CancelIndividualAnswer(QueryWrapper.QueryBuilder query)
        {
            IndividualAnswers.Remove(query);
        }

        private void DeleteIndividualAnswer(QueryWrapper.QueryBuilder query)
        {
            IndividualAnswers.Remove(query);

            if (IndividualAnswers.Count == 0)
            {
                AddNewIndividualAnswer();
            }
        }

        private void AddNewIndividualAnswer()
        {
            IndividualAnswers.Add(new QueryWrapper.QueryBuilder());
            IndividualAnswers[^1].ProblemNumber = IndividualAnswers.Count;
            IndividualAnswers[^1].Editing = true;

            if(IndividualAnswers.Count > 1)
            {
                IndividualAnswers[^1].Database = IndividualAnswers[^2].Database;
            }
        }

        private async Task CompleteIndividualAnswers()
        {
            // Should not need to parse the queries as they were added manually
            AnswerKeyQueries.Clear();
            AnswerKeyResults.Clear();
            foreach(QueryWrapper.QueryBuilder query in IndividualAnswers)
            {
                QueryWrapper newQuery = new QueryWrapper(query.Database, query.Query, query.AdditionalAttributes)
                {
                    ProblemNumber = query.ProblemNumber,
                    Points = query.Points
                };
                AnswerKeyQueries.Add(newQuery);

                try
                {
                    QueryResult result = await DbHelper!.ExecuteQuery(newQuery.Database, newQuery.Query);
                    result.QueryNum = query.ProblemNumber;
                    AnswerKeyResults.Add(result);
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine(e.Message);
                    newQuery.AppendLineToErrorMessage(e.Message);
                }
            }

            await DbHelper!.Cleanup();

            await InvokeAsync(async () =>
            {
                await AnswerKeyFinishedParse.InvokeAsync((AnswerKeyQueries, AnswerKeyResults));
            });
        }

        private void CancelIndividualAnswers()
        { 
            IndividualAnswers.Clear();
            IndividualAnswers.Add(new QueryWrapper.QueryBuilder());
            IndividualAnswers[0].ProblemNumber = 1;
            IndividualAnswers[0].Editing = true;
        }

        #endregion
    }
}
