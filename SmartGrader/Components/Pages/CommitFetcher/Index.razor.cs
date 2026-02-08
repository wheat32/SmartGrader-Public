using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace SmartGrader.Components.Pages.CommitFetcher;

public partial class Index : ComponentBase
{
    private String CanvasAssignmentLink
    {
        get;
        set
        {
            field = value;
            Submissions.Clear(); // clears automatically whenever input changes
        }
    } = String.Empty;
    private String GitHubClassroomAssignmentLink { get; set; } = String.Empty;
    
    private List<StudentSubmission> Submissions { get; set; } = [];
    private bool IsLoading { get; set; } = false;
    private bool IsPostingGrades { get; set; } = false;
    private bool IsAssignmentAQuiz { get; set; } = false;
    
    [Inject]
    private IHttpClientFactory HttpClientFactory { get; set; } = null!;
    [Inject]
    private IJSRuntime JSRuntime { get; set; } = null!;

    private async Task FetchRepos()
    {
        IsLoading = true;
        StateHasChanged();
        
        HttpClient httpClient = HttpClientFactory.CreateClient();

        List<StudentSubmission> submissions = await GetCanvasSubmissions(httpClient, Program.CANVAS_TOKEN);
        Submissions = await GetGithubRepos(httpClient, Program.GITHUB_TOKEN, GitHubClassroomAssignmentLink, submissions);
        IsLoading = false;
        StateHasChanged();
    }
    
    private async Task<List<StudentSubmission>> GetCanvasSubmissions(
        HttpClient http,
        String token)
    {
        Uri canvasUri = new Uri(CanvasAssignmentLink);
        (String courseId, String assignmentId) = GetCourseIdAndAssignmentId(CanvasAssignmentLink);
        
        String baseUrl = $"{canvasUri.Scheme}://{canvasUri.Host}";

        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        String url = $"{baseUrl}/api/v1/courses/{courseId}/assignments/{assignmentId}/submissions?include[]=user&per_page=100&student_ids[]=all";
        String resp = await http.GetStringAsync(url);

        using JsonDocument doc = JsonDocument.Parse(resp);
        List<StudentSubmission> list = [];

        String submissionType = doc.RootElement[0].GetProperty("submission_type").GetString() ?? "";
        bool isQuiz = String.IsNullOrEmpty(submissionType) == false && submissionType.Equals("online_quiz");
        int quizId = -1;
        JsonDocument? quizDoc = null;

        if (isQuiz)
        {
            String submissionBody = doc.RootElement[0].GetProperty("body").GetString() ?? "";
            Match match = Regex.Match(submissionBody, @"quiz:\s*(\d+)");
            if (match.Success == false || int.TryParse(match.Groups[1].Value, out quizId) == false)
            {
                throw new Exception("Invalid submission");
            }
            
            url = $"{baseUrl}/api/v1/courses/{courseId}/quizzes/{quizId}/submissions?include[]=user&per_page=100&student_ids[]=all";
            resp = await http.GetStringAsync(url);
            
            quizDoc = JsonDocument.Parse(resp);
        }


        foreach (JsonElement item in doc.RootElement.EnumerateArray())
        {
            String? commitId;
            JsonElement user = item.GetProperty("user");
            int userId = user.GetProperty("id").GetInt32();
            String sortableName = user.GetProperty("sortable_name").GetString() ?? "";

            if(sortableName.Equals("Student, Test", StringComparison.OrdinalIgnoreCase))
            {
                continue; // Skip test student
            }
            
            if (isQuiz)
            {
                int quizSubmission = -1;
                int highestAttempt = -1;

                foreach (JsonElement quizItem in quizDoc!.RootElement.GetProperty("quiz_submissions").EnumerateArray())
                {
                    int quizUserId = quizItem.GetProperty("user_id").GetInt32();

                    if (userId == quizUserId)
                    {
                        int attempt = quizItem.GetProperty("attempt").GetInt32();
                        if (attempt >= highestAttempt)
                        {
                            highestAttempt = attempt;
                            quizSubmission = quizItem.GetProperty("id").GetInt32();
                        }
                    }
                }
                
                commitId = await GetCommitsFromQuiz(quizId, courseId, quizSubmission, highestAttempt, token, baseUrl, http);
            }
            else // Normal assignment
            {
                String bodyHtml = item.GetProperty("body").GetString() ?? "";

                // Strip <p> tags Canvas wraps around text-entry submissions
                commitId = System.Text.RegularExpressions.Regex
                    .Replace(bodyHtml, "<.*?>", String.Empty)
                    .Replace("&nbsp;", String.Empty)
                    .Replace("\n", String.Empty)
                    .Trim();
            }
            
            double? currentScore = item.TryGetProperty("score", out var scoreProp) && 
                                   scoreProp.ValueKind != JsonValueKind.Null
                ? scoreProp.GetDouble()
                : null;
            #region Parse Name (firstName and lastName)
            String firstName = String.Empty;
            String lastName = String.Empty;

            if (String.IsNullOrWhiteSpace(sortableName) == false)
            {
                String[] parts = sortableName.Split(',', 2);
                if (parts.Length == 2)
                {
                    lastName = parts[0].Trim();
                    firstName = parts[1].Trim();
                }
            }
        
            if(String.IsNullOrWhiteSpace(firstName) || String.IsNullOrWhiteSpace(lastName))
            {
                String userName = user.GetProperty("name").GetString() ?? "";
                firstName = userName;
                lastName = "";
            }
            #endregion
            
            list.Add(new StudentSubmission
            {
                StudentId = userId,
                StudentFirstName = firstName,
                StudentLastName = lastName,
                CurrentScore = currentScore,
                SubmissionRepo = new Repo
                {
                    CommitId = commitId,
                    RepoUrl = null,
                    IsInitialCommit = false
                }
            });
        }
        
        list = list.OrderBy(s => s.StudentLastName)
            .ThenBy(s => s.StudentFirstName)
            .ToList();

        if(quizDoc != null)
        {
            quizDoc.Dispose();
        }
        
        IsAssignmentAQuiz = isQuiz;
        
        return list;
    }
    
    private static async Task<String?> GetCommitsFromQuiz(
        int quizId, 
        String courseId,
        int submissionId,
        int attempt,
        String token, 
        String baseUrl,
        HttpClient http)
    {
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        String resp;
        
        try
        {
            String url = $"{baseUrl}/api/v1/courses/{courseId}/quizzes/{quizId}/submissions/{submissionId}/events?attempt={attempt}&per_page=100";
            resp = await http.GetStringAsync(url);
        }
        catch (HttpRequestException e) // The student did not submit the quiz
        {
            return null;
        }
        
        using JsonDocument doc = JsonDocument.Parse(resp);
        
        JsonElement events = doc.RootElement.GetProperty("quiz_submission_events");

        String? targetQuestionId = null;
        String? latestCommitAnswer = null;

        // Step 1: Find the question ID containing "commit ID" in question_text or question_name
        foreach (JsonElement ev in events.EnumerateArray())
        {
            if (ev.GetProperty("event_type").GetString() == "submission_created")
            {
                if (ev.TryGetProperty("event_data", out JsonElement data) &&
                    data.TryGetProperty("quiz_data", out JsonElement quizData) &&
                    quizData.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement question in quizData.EnumerateArray())
                    {
                        String? text = question.GetProperty("question_text").GetString();
                        String? name = question.GetProperty("question_name").GetString();

                        if ((text != null && text.Contains("commit ID", StringComparison.OrdinalIgnoreCase)) ||
                            (name != null && name.Contains("commit ID", StringComparison.OrdinalIgnoreCase)))
                        {
                            targetQuestionId = question.GetProperty("id").GetRawText().Trim('"');
                            break;
                        }
                    }
                }
            }

            if (targetQuestionId != null)
            {
                break;
            }
        }

        if (targetQuestionId == null)
        {
            return null; // Couldn't find a question referencing "commit ID"
        }

        // Step 2: Scan for answer to that question ID
        foreach (JsonElement ev in events.EnumerateArray())
        {
            if (ev.GetProperty("event_type").GetString() == "question_answered")
            {
                if (ev.TryGetProperty("event_data", out JsonElement answers) &&
                    answers.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement answerItem in answers.EnumerateArray())
                    {
                        if (answerItem.GetProperty("quiz_question_id").GetString() == targetQuestionId)
                        {
                            String? rawAnswer = answerItem.GetProperty("answer").GetString();

                            if (String.IsNullOrWhiteSpace(rawAnswer) == false)
                            {
                                latestCommitAnswer = System.Text.RegularExpressions.Regex
                                    .Replace(rawAnswer, "<.*?>", String.Empty)
                                    .Trim();
                            }
                        }
                    }
                }
            }
        }

        return latestCommitAnswer;
    }

    private static async Task<List<StudentSubmission>> GetGithubRepos(
        HttpClient http,
        String token,
        String classroomAssignmentUrl,
        List<StudentSubmission> studentSubmissions)
    {
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SmartGraderApp");

        Uri uri = new Uri(classroomAssignmentUrl);
        String[] parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        String classroomSlug = parts[1];
        String assignmentSlug = parts[3];

        // Step 1: Get classroom ID
        String resp = await http.GetStringAsync("https://api.github.com/classrooms");
        using JsonDocument doc = JsonDocument.Parse(resp);

        int classroomId = doc.RootElement.EnumerateArray()
            .FirstOrDefault(c => (c.GetProperty("url").GetString() ?? "")
                .Contains(classroomSlug, StringComparison.OrdinalIgnoreCase))
            .GetProperty("id").GetInt32();

        await Task.Delay(300);

        // Step 2: Get assignment ID
        resp = await http.GetStringAsync($"https://api.github.com/classrooms/{classroomId}/assignments?per_page=100");
        using JsonDocument doc2 = JsonDocument.Parse(resp);

        int assignmentId = doc2.RootElement.EnumerateArray()
            .FirstOrDefault(a => (a.GetProperty("slug").GetString() ?? "") == assignmentSlug)
            .GetProperty("id").GetInt32();

        await Task.Delay(300);

        // Step 3: Get accepted assignments
        resp = await http.GetStringAsync($"https://api.github.com/assignments/{assignmentId}/accepted_assignments?per_page=100");
        using JsonDocument doc3 = JsonDocument.Parse(resp);

        List<JsonElement> accepted = doc3.RootElement.EnumerateArray().ToList();
        var commitMap = new Dictionary<String, List<Repo>>(StringComparer.OrdinalIgnoreCase);
        List<(String org, String repo, String repoUrl)> repoList = [];

        // Step 4: Pull repos
        foreach (JsonElement item in accepted)
        {
            String repoUrl = item.GetProperty("repository").GetProperty("html_url").GetString() ?? "";
            String fullName = item.GetProperty("repository").GetProperty("full_name").GetString() ?? "";
            if (String.IsNullOrEmpty(repoUrl) || String.IsNullOrEmpty(fullName)) continue;

            String[] repoParts = fullName.Split('/');
            if (repoParts.Length < 2) continue;

            String org = repoParts[0];
            String repo = repoParts[1];
            repoList.Add((org, repo, repoUrl));
        }

        // Figure out the initial commit by comparing the first two repos
        HashSet<String> firstRepoCommits = [];
        String initialCommitId = String.Empty;
        for (int i = 0; i < 2; i++)
        {
            (String org, String repo, _) = repoList[i];

            String commitsResp = await http.GetStringAsync($"https://api.github.com/repos/{org}/{repo}/commits?per_page=100");
            using JsonDocument commitsDoc = JsonDocument.Parse(commitsResp);

            foreach (JsonElement commit in commitsDoc.RootElement.EnumerateArray())
            {
                String sha = commit.GetProperty("sha").GetString() ?? "";
                if (String.IsNullOrEmpty(sha)) continue;

                if (i == 0)
                {
                    firstRepoCommits.Add(sha);
                }
                else if (firstRepoCommits.Contains(sha))
                {
                    initialCommitId = sha;
                    break;
                }
            }

            await Task.Delay(500);
        }
        
        // Populate commitMap from all repos
        foreach ((String org, String repo, String repoUrl) in repoList)
        {
            String commitsResp;

            try
            {
                commitsResp =
                    await http.GetStringAsync($"https://api.github.com/repos/{org}/{repo}/commits?per_page=100");
                
                using JsonDocument commitsDoc = JsonDocument.Parse(commitsResp);

                foreach (JsonElement commit in commitsDoc.RootElement.EnumerateArray())
                {
                    String sha = commit.GetProperty("sha").GetString() ?? "";
                    if (String.IsNullOrEmpty(sha)) continue;

                    Repo repoEntry = new Repo
                    {
                        CommitId = sha,
                        RepoUrl = $"{repoUrl}/tree/{sha}",
                        IsInitialCommit = false
                    };

                    if (commitMap.TryGetValue(sha, out List<Repo>? list) == false)
                    {
                        list = [];
                        commitMap[sha] = list;
                    }

                    // Avoid duplicate entries for same repo URL
                    if (list.All(l => l.RepoUrl != repoEntry.RepoUrl))
                    {
                        list.Add(repoEntry);
                    }
                }

                await Task.Delay(300);
            }
            catch (HttpRequestException e)
            {
                // Conflict = The repository has no commits, including no initial commit (completely empty repo)
                if (e.StatusCode != HttpStatusCode.Conflict)
                {
                    Console.Error.WriteLine(e);
                    throw;
                }
            }
        }

        // Match against Canvas commit IDs
        List<StudentSubmission> results = [];
        foreach (StudentSubmission s in studentSubmissions)
        {
            if (String.IsNullOrWhiteSpace(s.SubmissionRepo.CommitId))
            {
                s.SubmissionRepo.RepoUrl = null;
                results.Add(s);
            }
            else if (s.SubmissionRepo.CommitId == initialCommitId)
            {
                s.SubmissionRepo.RepoUrl = null;
                s.SubmissionRepo.IsInitialCommit = true;
                results.Add(s);
            }
            else if (commitMap.TryGetValue(s.SubmissionRepo.CommitId, out List<Repo>? links))
            {
                s.SubmissionRepo.RepoUrl = links.FirstOrDefault()?.RepoUrl;
                s.SubmissionRepo.IsInitialCommit = false;
                results.Add(s);
            }
            else // Commit not found
            {
                s.SubmissionRepo.RepoUrl = null;
                s.SubmissionRepo.IsInitialCommit = false;
                results.Add(s);
            }
        }

        return results;
    }

    private static (String courseId, String assignmentId) GetCourseIdAndAssignmentId(String canvasAssignmentLink)
    {
        Uri canvasUri = new Uri(canvasAssignmentLink);
        String[] parts = canvasUri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        String courseId = parts[1];      // "courses/{id}/assignments/{id}"
        String assignmentId;

        if (canvasAssignmentLink.Contains("speed_grader", StringComparison.OrdinalIgnoreCase))
        {
            Dictionary<String, String> queryParts = canvasUri.Query.TrimStart('?').Split('&').ToDictionary(x => x.Split('=')[0], x => x.Split('=')[1]);
            assignmentId = queryParts["assignment_id"];
        }
        else
        {
            assignmentId = parts[3];
        }
        
        return (courseId, assignmentId);
    }

    private async Task Post0SAndCommentsToStudentsWithInvalidCommitIds()
    {
        IsPostingGrades = true;
        StateHasChanged();
        Uri canvasUri = new Uri(CanvasAssignmentLink);
        (String courseId, String assignmentId) = GetCourseIdAndAssignmentId(CanvasAssignmentLink);

        HttpClient http = HttpClientFactory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Program.CANVAS_TOKEN);

        String baseUrl = $"{canvasUri.Scheme}://{canvasUri.Host}";

        const String commentStart = "<h3>[SmartGrader]</h3><br /><p>";
        const String commentEnd = "</p><br /><p><i>This comment was automatically generated by SmartGrader. If you have any questions, please reach out to your instructor.</i></p>";
        
        foreach (StudentSubmission s in Submissions)
        {
            StringBuilder comment = new StringBuilder(commentStart);

            // Only post if they don't already have a score
            if (s.CurrentScore != null)
            {
                continue;
            }
            if (s.SubmissionRepo.IsInitialCommit)
            {
                comment.Append("Your submission only references the repository's initial commit, which contains none of your code. Because there is no work provided to evaluate, this submission cannot be graded and receives a score of 0. In the future, please make sure to push your project files so that I can review your work.");
            }
            else if (String.IsNullOrWhiteSpace(s.SubmissionRepo.RepoUrl))
            {
                comment.Append("The commit ID you provided does not exist in your GitHub repository. Because there is no work provided to evaluate, this submission cannot be graded and receives a score of 0. In the future, please make sure to push your project files and provide a valid commit ID so that I can review your work.");
            }
            else
            {
                continue;
            }
            
            comment.Append(commentEnd);
            
            // POCO
            var payload = new
            {
                submission = new
                {
                    posted_grade = "0"
                },
                comment = new
                {
                    text_comment = comment.ToString()
                }
            };

            String json = JsonSerializer.Serialize(payload);

            StringContent content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            String url = $"{baseUrl}/api/v1/courses/{courseId}/assignments/{assignmentId}/submissions/{s.StudentId}";

            HttpResponseMessage resp = await http.PutAsync(url, content);
            if (resp.IsSuccessStatusCode == false)
            {
                await Console.Error.WriteLineAsync($"Failed to post 0/comment for {s.StudentName} ({s.StudentId}): {resp.StatusCode}");
            }
        }
        
        // Call createToast in site.js
        await JSRuntime.InvokeVoidAsync("createToast", "Commit Fetcher", "Finished posting grades and comments.");
        
        IsPostingGrades = false;
    }
    
    private async Task DownloadPythonScript()
    {
        if (String.IsNullOrWhiteSpace(GitHubClassroomAssignmentLink))
        {
            await JSRuntime.InvokeVoidAsync("createToast", "Commit Fetcher", "Missing GitHub assignment link.");
            return;
        }

        // Use last part of the slug as assignment name (e.g. "assignment-3")
        String[] parts = new Uri(GitHubClassroomAssignmentLink).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        String assignmentName = parts.Length >= 4 ? parts[3] : "Assignment";

        StringBuilder python = new StringBuilder();
        python.AppendLine("import os");
        python.AppendLine("import subprocess");
        python.AppendLine();
        python.AppendLine($"assignment_name = \"{assignmentName}\"");
        python.AppendLine("os.makedirs(assignment_name, exist_ok=True)");
        python.AppendLine("os.chdir(assignment_name)");
        python.AppendLine();

        foreach (StudentSubmission s in Submissions
                     .OrderByDescending(s => s.StudentLastName)
                     .ThenByDescending(s => s.StudentFirstName))
        {
            if (String.IsNullOrWhiteSpace(s.SubmissionRepo.CommitId)
                || String.IsNullOrWhiteSpace(s.SubmissionRepo.RepoUrl) 
                || s.SubmissionRepo.IsInitialCommit)
            {
                continue; // skip invalid repos
            }

            String folderName = $"{s.StudentLastName}_{s.StudentFirstName}".Replace("\"", "").Replace("/", "_");
            String repoUrl = s.SubmissionRepo.RepoUrl.Split("/tree/")[0];
            String commit = s.SubmissionRepo.CommitId;

            python.AppendLine($"print(\"Cloning {s.StudentName}'s repository...\")");
            python.AppendLine($"os.makedirs(\"{folderName}\", exist_ok=True)");
            python.AppendLine($"subprocess.run([\"git\", \"clone\", \"{repoUrl}\", \"{folderName}\"], check=True)");
            python.AppendLine($"subprocess.run([\"git\", \"-C\", \"{folderName}\", \"checkout\", \"{commit}\"], check=True)");
            // Ensure fully fresh working directory
            python.AppendLine($"subprocess.run([\"git\", \"-C\", \"{folderName}\", \"reset\", \"--hard\"], check=True)");
            python.AppendLine($"subprocess.run([\"git\", \"-C\", \"{folderName}\", \"ls-files\"], check=True)");

            // Windows-only FS refresh (fast version)
            python.AppendLine("if os.name == 'nt':");
            python.AppendLine($"    subprocess.run(['powershell', '-Command', 'Get-ChildItem -Recurse \\\"{folderName}\\\" > $null'], shell=True)");
            python.AppendLine();
        }
        
        python.AppendLine("print(\"All done!\")");

        // Download via JS (Blazor trick)
        String base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(python.ToString()));
        String fileName = $"smartgrader_fetch_{assignmentName.Replace(" ", "_")}.py";
        await JSRuntime.InvokeVoidAsync("downloadBase64File", "text/x-python", base64, fileName);
    }
}

#region Models
public sealed class StudentSubmission
{
    public required int StudentId { get; init; }
    public required String StudentFirstName { get; init; }
    public required String StudentLastName { get; init; }
    public String StudentName => $"{StudentFirstName} {StudentLastName}";
    public required double? CurrentScore { get; set; }
    public required Repo SubmissionRepo { get; set; }
}

public sealed class Repo
{
    public String? CommitId { get; set; }
    public String? RepoUrl { get; set; }
    public bool IsInitialCommit { get; set; }
}
#endregion