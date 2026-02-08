using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Text;
using System.Text.RegularExpressions;

namespace SmartGrader.Utils
{
    public partial class QueryChecker
    {
        [GeneratedRegex(@"(UPPER|LOWER)\s*\(\s*\w+\s*\)\s*(=|LIKE)\s*'([^']+)'", RegexOptions.IgnoreCase, "en-US")]
        private static partial Regex UpperLowerRegex();
        
        private AIArbitrator AIArbitrator { get; init; }

        public QueryChecker(AIArbitrator aiArbitrator)
        {
            AIArbitrator = aiArbitrator;
        }

        public async Task<(String comment, String correctStatus)> CheckAnswers(
            QueryWrapper answer, QueryWrapper student,
            QueryResult answerResult, QueryResult studentResult)
        {
            bool validResults = true;
            bool resultsMatch = false;
            String? explanation = String.IsNullOrEmpty(student.ErrorMessage) ? null : student.ErrorMessage;

            // Trying my best to normalize these queries :')
            String answerQuery = String.Join(' ', answer.Query.Replace(Environment.NewLine, " ")
                .Replace("\n", " ").Replace("\t", " ")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Replace("( ", "(").Replace("(", " (")
                .Replace(" )", ")")
                .Replace("  ", " ");
            String studentQuery = String.Join(' ', student.Query.Replace(Environment.NewLine, " ")
                .Replace("\n", " ").Replace("\t", " ")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Replace("( ", "(").Replace("(", " (")
                .Replace(" )", ")")
                .Replace("  ", " ");

            // Check query equality first
            if (answerQuery.Equals(studentQuery))
            {
                validResults = true;
            }
            else
            {
                CheckForDisparityLines(answer, student);

                String whereClause = String.Empty;

                #region Checking for double quotes in WHERE clause
                // First check if there is a WHERE clause in the student's query.

                if (student.Query.Contains("WHERE", StringComparison.OrdinalIgnoreCase))
                {
                    whereClause = student.Query.Substring(student.Query.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase) + 5);
                    //End substring at either GROUP BY, ORDER BY, or the end of the query.
                    //Some students may forget a semi-colon.
                    if (whereClause.Contains("GROUP BY", StringComparison.OrdinalIgnoreCase))
                    {
                        whereClause = whereClause.Substring(0, whereClause.IndexOf("GROUP BY", StringComparison.OrdinalIgnoreCase));
                    }
                    else if (whereClause.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase))
                    {
                        whereClause = whereClause.Substring(0, whereClause.IndexOf("ORDER BY", StringComparison.OrdinalIgnoreCase));
                    }
                    else if (whereClause.Contains(';'))
                    {
                        whereClause = whereClause.Substring(0, whereClause.IndexOf(";", StringComparison.OrdinalIgnoreCase));
                    }

                    if (whereClause.Contains('"'))
                    {
                        validResults = false;
                        if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                        explanation += "Do not use double-quotes in the WHERE clause. Double-quotes are typically reserved for identifiers like table or column names, while single-quotes are used to denote string literals.";
                    }
                }

                #endregion
                
                #region Checking for backticks in HAVING clause
                // Check if there is a HAVING clause in the student's query.
                if (student.Query.Contains("HAVING", StringComparison.OrdinalIgnoreCase))
                {
                    String havingClause = student.Query.Substring(student.Query.IndexOf("HAVING", StringComparison.OrdinalIgnoreCase) + 6);
                    //End substring at either ORDER BY, or the end of the query.
                    //Some students may forget a semi-colon.
                    if (havingClause.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase))
                    {
                        havingClause = havingClause.Substring(0, havingClause.IndexOf("ORDER BY", StringComparison.OrdinalIgnoreCase));
                    }
                    else if (havingClause.Contains(';'))
                    {
                        havingClause = havingClause.Substring(0, havingClause.IndexOf(";", StringComparison.OrdinalIgnoreCase));
                    }

                    if (havingClause.Contains('`'))
                    {
                        validResults = false;
                        if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                        // explanation += "Avoid using backticks in the HAVING clause. Backticks are MySQL-specific for quoting identifiers. In standard SQL, use double-quotes for identifiers or no quotes at all when names are simple and not reserved keywords.";
                        explanation += "Avoid using backticks in the HAVING clause. Aliases are not yet defined as the HAVING clause executes before the SELECT clause. Use the original column names or expressions instead.";
                    }
                }
                #endregion

                #region Checking for single-quotes and backticks in the SELECT clause
                // Check if there is a SELECT clause first.
                if (student.Query.Contains("SELECT", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        String selectClause = student.Query.Substring(student.Query.IndexOf("SELECT", StringComparison.OrdinalIgnoreCase) + 6);
                        selectClause = selectClause.Substring(0, selectClause.IndexOf("FROM", StringComparison.OrdinalIgnoreCase));

                        if (selectClause.Contains('\''))
                        {
                            // Create a list of the positions of all starting single-quotes.
                            List<int> singleQuotePositions = [];
                            int index = selectClause.IndexOf('\'');
                            bool skipNext = false;
                            while (index != -1)
                            {
                                // Skips end quotes
                                if (skipNext == false)
                                {
                                    singleQuotePositions.Add(index);
                                    skipNext = true;
                                }
                                else
                                {
                                    skipNext = false;
                                }
                                index = selectClause.IndexOf('\'', index + 1);
                            }

                            for (int i = 0; i < singleQuotePositions.Count; i++)
                            {
                                int pos = singleQuotePositions[i];
                                int startingPosition = i == 0 ? 0 : singleQuotePositions[i - 1];
                                String strSelection = selectClause[startingPosition..pos];

                                // Does CONCAT exist between the single quotes?
                                if (strSelection.Contains("CONCAT", StringComparison.OrdinalIgnoreCase) == false)
                                {
                                    validResults = false;
                                    if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                                    explanation += "Do not use single-quotes in the SELECT clause. Single-quotes are used in the WHERE clause of a SQL query to denote string literals, while double-quotes are typically reserved for identifiers like table or column names.";
                                    break;
                                }
                            }
                        }
                        
                        // Check for backticks
                        if (selectClause.Contains('`'))
                        {
                            validResults = false;
                            if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                            explanation += "Avoid using backticks in the SELECT clause. Backticks are MySQL-specific for quoting identifiers. In standard SQL, use double-quotes for identifiers or no quotes at all when names are simple and not reserved keywords.";
                        }
                    }
                    catch
                    {
                        validResults = false;
                        if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                        explanation += "Malformed SELECT clause.";
                    }
                }
                #endregion
                
                #region NATURAL JOIN check
                if(student.Query.Contains("NATURAL JOIN", StringComparison.OrdinalIgnoreCase))
                {
                    validResults = false;
                    if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                    explanation += "Do not use NATURAL JOIN. NATURAL JOIN is not recommended because it can lead to ambiguous results.";
                }
                #endregion

                #region JOIN USING check
                // Students should not use the USING clause in a JOIN.
                String studentFromClause = String.Empty;

                if (student.Query.Contains("FROM", StringComparison.OrdinalIgnoreCase))
                {
                    studentFromClause = student.Query.Substring(student.Query.IndexOf("FROM", StringComparison.OrdinalIgnoreCase) + 4);
                    //End substring at either WHERE, GROUP BY, ORDER BY, or the end of the query.
                    //Some students may forget a semi-colon.
                    if (studentFromClause.Contains("WHERE", StringComparison.OrdinalIgnoreCase))
                    {
                        studentFromClause = studentFromClause.Substring(0, studentFromClause.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase));
                    }
                    else if (studentFromClause.Contains("GROUP BY", StringComparison.OrdinalIgnoreCase))
                    {
                        studentFromClause = studentFromClause.Substring(0, studentFromClause.IndexOf("GROUP BY", StringComparison.OrdinalIgnoreCase));
                    }
                    else if (studentFromClause.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase))
                    {
                        studentFromClause = studentFromClause.Substring(0, studentFromClause.IndexOf("ORDER BY", StringComparison.OrdinalIgnoreCase));
                    }
                    else if (studentFromClause.Contains(";"))
                    {
                        studentFromClause = studentFromClause.Substring(0, studentFromClause.IndexOf(";", StringComparison.OrdinalIgnoreCase));
                    }

                    if (studentFromClause.Contains("JOIN", StringComparison.OrdinalIgnoreCase) 
                        && studentFromClause.Contains("USING", StringComparison.OrdinalIgnoreCase))
                    {
                        validResults = false;
                        if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                        explanation += "Do not use the USING clause in a JOIN. The USING clause is not recommended because it can lead to ambiguous results.";
                    }
                }

                #endregion

                #region Case insensitivity check
                // If my answer uses UPPER or LOWER in a WHERE clause and the student doesn't...
                String answerWhereClause = String.Empty;

                if (answer.Query.Contains("WHERE", StringComparison.OrdinalIgnoreCase))
                {
                    answerWhereClause = answer.Query.Substring(answer.Query.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase) + 5);
                    //End substring at either GROUP BY, ORDER BY, or the end of the query.

                    if (answerWhereClause.Contains("GROUP BY", StringComparison.OrdinalIgnoreCase))
                    {
                        answerWhereClause = answerWhereClause.Substring(0, answerWhereClause.IndexOf("GROUP BY", StringComparison.OrdinalIgnoreCase));
                    }
                    else if (answerWhereClause.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase))
                    {
                        answerWhereClause = answerWhereClause.Substring(0, answerWhereClause.IndexOf("ORDER BY", StringComparison.OrdinalIgnoreCase));
                    }
                    else if (answerWhereClause.Contains(';'))
                    {
                        answerWhereClause = answerWhereClause.Substring(0, answerWhereClause.IndexOf(";", StringComparison.OrdinalIgnoreCase));
                    }

                    if (answerWhereClause.Contains("UPPER", StringComparison.OrdinalIgnoreCase) 
                        || answer.Query.Contains("LOWER", StringComparison.OrdinalIgnoreCase))
                    {
                        if (whereClause.Contains("UPPER", StringComparison.OrdinalIgnoreCase) == false
                            && whereClause.Contains("LOWER", StringComparison.OrdinalIgnoreCase) == false)
                        {
                            validResults = false;
                            if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                            explanation += "Remember that SQL specification states that string comparisons are case-sensitive. If you are comparing strings, you should use the UPPER() or LOWER() functions to ensure that the comparison is case-insensitive.";
                        }
                        
                        // Check for mismatched case in UPPER/LOWER comparisons
                        // Regex explanation: The pattern looks for either UPPER or LOWER followed
                        //  by an opening parenthesis, a variable name, and an equals sign, followed
                        //  by a string literal in single quotes.
                        Regex upperLowerRegex = UpperLowerRegex();
                        MatchCollection matches = upperLowerRegex.Matches(whereClause);

                        foreach (Match match in matches)
                        {
                            String function = match.Groups[1].Value; // UPPER or LOWER
                            String literal = match.Groups[3].Value; // The string literal being compared

                            if ((function.Equals("UPPER", StringComparison.OrdinalIgnoreCase) && literal.Any(char.IsLower)) ||
                                (function.Equals("LOWER", StringComparison.OrdinalIgnoreCase)  && literal.Any(char.IsUpper)))
                            {
                                validResults = false;
                                if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                                explanation += $"The use of {function} with the string literal '{literal}' is inconsistent. Ensure the case of the literal matches the function being used.";
                            }
                        }
                        
                    }
                }
                #endregion

                if (CheckResults(answerResult, studentResult, out String resultExplanation) == false)
                {
                    validResults = false;
                    if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                    explanation += resultExplanation
                        .Replace("'_temp", "'");
                }
                else
                {
                    resultsMatch = true;
                }
                
                #region Are there errors from parsing?
                if(String.IsNullOrWhiteSpace(student.ErrorMessage) == false)
                {
                    validResults = false;
                }
                #endregion

                #region AI feedback
                if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;

                String? aiFeedback = await AICheckQuery(answer, student);

                if(String.IsNullOrWhiteSpace(aiFeedback))
                {
                    aiFeedback = "The AI was unable to provide feedback. Please review the query manually.";
                }
                else if(aiFeedback.Trim().StartsWith("ERROR: The prompt size exceeds the context", StringComparison.OrdinalIgnoreCase))
                {
                    aiFeedback = "The AI was unable to provide feedback due to the length of the queries. Please review the query manually.";
                }

                if (aiFeedback.Contains("</think>", StringComparison.OrdinalIgnoreCase))
                {
                    const int endThinkTagLength = 8;
                    // Insert "AI Feedback:" after the </think> tag
                    int endThink = aiFeedback.IndexOf("</think>", StringComparison.OrdinalIgnoreCase);
                    // Add to the explanation the thinking process of the AI
                    explanation += aiFeedback.Substring(0, endThink + endThinkTagLength);
                    // Add the "AI Feedback:" after the </think> tag
                    explanation += Environment.NewLine + "AI Feedback: ";
                    // Add the rest of the feedback
                    explanation += $"<i>{aiFeedback.Substring(endThink + endThinkTagLength)}</i>";
                }
                else
                {
                    explanation += $"AI Feedback: <i>{aiFeedback}</i>";
                }
                
                #endregion
            }

            if (validResults == false && resultsMatch == true)
            {
                if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                explanation += "<strong>Results match.</strong>";
            }
            else if(validResults == false && resultsMatch == false)
            {
                if (String.IsNullOrWhiteSpace(explanation) == false) explanation += Environment.NewLine;
                explanation += "<strong style=\"color: red;\">Results do not match.</strong>";
            }

            String correctStatus = validResults ? "correct" : "incorrect";
            String comment = String.Empty;

            if (String.IsNullOrWhiteSpace(explanation))
            {
                comment = validResults ? "Correct!" : String.Empty;
            }
            else
            {
                comment = explanation;
            }

            return (comment, correctStatus);
        }

        private void CheckForDisparityLines(QueryWrapper answerQuery, QueryWrapper studentQuery)
        {
            String[] answerQueryLines = answerQuery.Query.Split(Environment.NewLine);
            String[] studentQueryLines = studentQuery.Query.Split(Environment.NewLine);

            if (answerQueryLines.Length <= 1)
            {
                answerQueryLines = answerQuery.Query.Split("\n");
            }

            if (studentQueryLines.Length <= 1)
            {
                studentQueryLines = studentQuery.Query.Split("\n");
            }

            int maxLines = Math.Max(answerQueryLines.Length, studentQueryLines.Length);

            for (int i = 0; i < maxLines; i++)
            {
                if (i >= studentQueryLines.Length)
                {
                    break;
                }
                else if (i >= answerQueryLines.Length)
                {
                    studentQuery.DisparityLines.Add(i);
                }
                else if (answerQueryLines[i].Trim().Equals(studentQueryLines[i].Trim()) == false)
                {
                    studentQuery.DisparityLines.Add(i);
                }
            }
        }

        private bool CheckResults(QueryResult answerResults, QueryResult studentResults, out String explanation)
        {
            explanation = String.Empty;
            String answerString = String.Empty;
            String answerColumnList = String.Empty;
            String studentString = String.Empty;
            String studentColumnList = String.Empty;

            if(studentResults == null)
            {
                explanation = "No results found.";
                return false;
            }

            if (answerResults.ResultType != studentResults.ResultType)
            {
                return false;
            }
            else if (answerResults.ResultType == QueryResultType.List)
            {
                try
                {
                    List<dynamic> answerData = (List<dynamic>)answerResults.Result!;
                    List<dynamic> studentData = (List<dynamic>)studentResults.Result!;

                    if (answerData[0] is String && studentData[0] is String
                            && answerData[0].Equals("dummy")
                            && studentData[0].Equals("dummy"))
                    { 
                        answerData = answerData.Skip(1).ToList();
                        studentData = studentData.Skip(1).ToList();
                    }

                    StringBuilder stringBuilder = new StringBuilder();
                    answerColumnList = String.Join(", ", ((IDictionary<String, object>)answerData[0]).Keys);

                    foreach (var row in answerData)
                    {
                        foreach (var prop in ((IDictionary<String, object>)row).Keys)
                        {
                            stringBuilder.Append($"{prop}: {((IDictionary<String, object>)row)[prop]}\n");
                        }
                        stringBuilder.Append(Environment.NewLine); // Add a newline between rows
                    }

                    answerString = stringBuilder.ToString();

                    stringBuilder.Clear();
                    studentColumnList = String.Join(", ", ((IDictionary<String, object>)studentData[0]).Keys);

                    foreach (var row in studentData)
                    {
                        foreach (var prop in ((IDictionary<String, object>)row).Keys)
                        {
                            stringBuilder.Append($"{prop}: {((IDictionary<String, object>)row)[prop]}\n");
                        }
                        stringBuilder.Append(Environment.NewLine); // Add a newline between rows
                    }

                    studentString = stringBuilder.ToString();
                }
                catch(Exception e)
                {
#if DEBUG
                    Debugger.Break();
                    Console.Error.WriteLine(e.Message);
#endif

                    explanation = "Invalid results.";
                    return false;
                }
            }

            if(answerColumnList.Equals(studentColumnList) == false)
            {
                explanation = "The returned column list is incorrect.";
                return false;
            }

            return answerString.Equals(studentString);
        }

        public async Task<String?> AICheckQuery(QueryWrapper answer, QueryWrapper student)
        {
            const String systemPrompt =
                "You are my teaching assistant. The first query you will receive is the correct answer from the answer key. " +
                "The second query is from the student. Speak to the student directly in second-person pronouns (\"you\"/\"your\")." +
                "Do NOT refer to the answer key, the correct answer, or first query in your response. ";
            String prompt = systemPrompt + "In one or two sentences, why is the student's query incorrect?" + Environment.NewLine;
            prompt += $"Query 1: {Environment.NewLine}{answer.Query}" + Environment.NewLine + $"Query 2: {Environment.NewLine}{student.Query}";

            String? response = await AIArbitrator.MakeRequest(prompt);
            
            // Replace every instance of "The student's" with "Your" keeping the correct capitalization.
            //  If there was a <thinking> tag, only replace after the end tag
            if (response != null)
            {
                int endThinkTag = response.IndexOf("</think>", StringComparison.OrdinalIgnoreCase);
                if (endThinkTag != -1)
                {
                    response = response[..endThinkTag] + ReplaceStudentPhrases(response[endThinkTag..]);
                }
                else
                {
                    response = ReplaceStudentPhrases(response);
                }
            }

            return response;
        }
        
        String ReplaceStudentPhrases(String input) =>
            input.Replace("The student's", "Your").Replace("the student's", "your")
                .Replace("The student’s", "Your").Replace("the student’s", "your")
                .Replace("The student", "You").Replace("the student", "you")
                .Replace("They", "You").Replace("they", "you")
                .Replace("second query", "query")
                .Replace("in the first query.", ".")
                .Replace("Query 2", "Your query").Replace("query 2", "your query")
                .Replace("in the original query", String.Empty, StringComparison.InvariantCultureIgnoreCase);
    }
}
