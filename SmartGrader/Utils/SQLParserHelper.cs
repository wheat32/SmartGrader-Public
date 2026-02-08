using System;
using System.Text.RegularExpressions;

namespace SmartGrader.Utils
{
    public partial class SQLParserHelper
    {
        [GeneratedRegex(@"^\d")]
        private static partial Regex StartsWithNumber();
        [GeneratedRegex("[^0-9]")]
        private static partial Regex IsNotNumber();
        [GeneratedRegex(@"\d+")]
        private static partial Regex IsNumber();

        private AIArbitrator AiArbitrator { get; init; }

        private static readonly String[] SQLKeywords = [
            "ADD", "ADD CONSTRAINT", "ALL", "ALTER", "ALTER COLUMN", "ALTER TABLE", "AND", "ANY", "AS", "ASC", "BACKUP DATABASE", "BETWEEN", "CASE", "CHECK", "COLUMN", "CONSTRAINT", "CREATE", "CREATE DATABASE", "CREATE INDEX", "CREATE OR REPLACE VIEW", "CREATE TABLE", "CREATE PROCEDURE", "CREATE UNIQUE INDEX", "CREATE VIEW", "DATABASE", "DEFAULT", "DELETE", "DESC", "DISTINCT", "DROP", "DROP COLUMN", "DROP CONSTRAINT", "DROP DATABASE", "DROP DEFAULT", "DROP INDEX", "DROP TABLE", "DROP VIEW", "EXEC", "EXISTS", "FOREIGN KEY", "FROM", "FULL OUTER JOIN", "GROUP BY", "HAVING", "IN", "INDEX", "INNER JOIN", "INSERT INTO", "INSERT INTO SELECT", "IS NULL", "IS NOT NULL", "JOIN", "LEFT JOIN", "LIKE", "LIMIT", "NOT", "NOT NULL", "OR", "ORDER BY", "OUTER JOIN", "PRIMARY KEY", "PROCEDURE", "RIGHT JOIN", "ROWNUM", "SELECT", "SELECT DISTINCT", "SELECT INTO", "SELECT TOP", "SET", "TABLE", "TOP", "TRUNCATE TABLE", "UNION", "UNION ALL", "UNIQUE", "UPDATE", "VALUES", "VIEW", "WHERE"
        ];

        public SQLParserHelper(AIArbitrator aiArbitrator)
        {
            AiArbitrator = aiArbitrator;
        }

        public List<QueryWrapper> ParseQueries(String text, bool answerKey = false)
        {
            #region Preparing the lines
            String[] lines = text.Split(Environment.NewLine);

            if (lines.Length <= 1)
            {
                lines = text.Split("\n");
            }

            if (lines.Length <= 1)
            {
                return [];
            }

            lines = lines.Select(x => x.TrimEnd()).ToArray();
            #endregion

            List<QueryWrapper> queries = [];
            List<String> additionalAttributes = [];
            String databaseSelected = String.Empty;
            String currentQuery = String.Empty;
            int points = 1;
            int questionNumber = -1;

            for (int i = 0; i < lines.Length; i++)
            {
                String currentLine = lines[i];

                if (String.IsNullOrWhiteSpace(currentLine) && questionNumber == -1)
                {
                    continue;
                }
                else if (currentLine.TrimStart().StartsWith("USE ", StringComparison.OrdinalIgnoreCase)
                    && (currentLine.Trim().Split().Length == 2
                        || (currentLine.Trim().Split().Length == 3 
                            && currentLine.Trim().Split()[2].Equals(";"))))
                {
                    if (questionNumber != -1 && String.IsNullOrWhiteSpace(currentQuery) == false)
                    {
                        queries.Add(new QueryWrapper(databaseSelected, currentQuery, additionalAttributes, questionNumber, points));
                    }

                    databaseSelected = currentLine.Trim().Split()[1].Replace(";", "");
                    currentQuery = String.Empty;
                    additionalAttributes = [];
                }
                // Handle comments
                else if (currentLine.Trim().StartsWith("--") || currentLine.Trim().StartsWith('#'))
                {
                    // If the current line contains a number and is less
                    //  than 14 characters long...
                    if (IsNumber().IsMatch(currentLine.Trim())
                        && currentLine.Replace("--", "")
                            .Replace("#", "")
                            .Replace("Extra Credit", String.Empty, StringComparison.OrdinalIgnoreCase)
                            .Trim().Length < 15)
                    {
                        if (questionNumber != -1 && String.IsNullOrWhiteSpace(currentQuery) == false)
                        {
                            queries.Add(new QueryWrapper(databaseSelected, currentQuery, additionalAttributes, questionNumber, points));
                            currentQuery = String.Empty;
                            additionalAttributes= [];

                            // Did the last query end in a semi-colon?
                            if (queries[^1].Query.TrimEnd().EndsWith(';') == false)
                            {
                                queries[^1].AppendLineToErrorMessage("Query did not end with a semicolon.");
                            }
                        }
                        questionNumber = int.Parse(IsNotNumber().Replace(currentLine, String.Empty));
                    }
                    else
                    {
                        // Remove the -- or # and add the comment to the additional attributes
                        currentLine = currentLine[..5].Replace("#", "").Replace("--", "").TrimStart() + currentLine[5..].TrimEnd();

                        if (currentLine.Contains("extra credit", StringComparison.OrdinalIgnoreCase) &&
                            answerKey == true)
                        {
                            points = 0;
                        }

                        additionalAttributes.Add(currentLine);
                    }
                }
                // More than one answer
                else if (currentLine.Trim().Equals("OR", StringComparison.OrdinalIgnoreCase)
                    && answerKey == true)
                {
                    for (; i < lines.Length; i++)
                    {
                        if (String.IsNullOrWhiteSpace(lines[i]) || lines[i].EndsWith(';'))
                        {
                            break;
                        }
                    }
                }
                else if (StartsWithNumber().IsMatch(currentLine.Trim()))
                {
                    if (questionNumber == -1)
                    {
                        questionNumber = int.Parse(IsNotNumber().Replace(currentLine, String.Empty));

                        // Remove the number from the line and check if there is more after it
                        int index = 0;
                        while (index < currentLine.Length && Char.IsLetter(currentLine[index]) == false)
                        {
                            index++;
                        }

                        if (index < currentLine.Length)
                        {
                            currentQuery += currentLine[index..] + Environment.NewLine;
                        }
                    }
                    // If the only thing on this line is a number...
                    else if (IsNumber().IsMatch(currentLine.Trim())
                        && currentLine.Trim().Length < 10)
                    {
                        if (IsQueryEmpty(currentQuery) == false)
                        {
                            queries.Add(new QueryWrapper(databaseSelected, currentQuery, additionalAttributes, questionNumber, points));
                        }

                        // Did the last query end in a semi-colon?
                        if (queries[^1].Query.TrimEnd().EndsWith(';') == false)
                        {
                            queries[^1].AppendLineToErrorMessage("Query did not end with a semicolon.");
                        }

                        currentQuery = String.Empty;
                        additionalAttributes = [];
                        questionNumber = int.Parse(IsNotNumber().Replace(currentLine, String.Empty));
                    }
                    else if (currentQuery.TrimEnd().EndsWith(';')) // Or the last line ended with a semi-colon
                    {
                        queries.Add(new QueryWrapper(databaseSelected, currentQuery, additionalAttributes, questionNumber, points));
                        additionalAttributes = [];

                        // Strip off the number and add the rest to the currentQuery.
                        //  Strip until a SQL keyword is found.
                        int index = 0;
                        while (index < currentLine.Length && 
                            SQLKeywords.Any(s => currentLine[index..].StartsWith(s, StringComparison.OrdinalIgnoreCase)) == false)
                        {
                            index++;
                        }

                        if (index < currentLine.Length)
                        {
                            currentQuery = currentLine[index..] + Environment.NewLine;
                        }

                        questionNumber = int.Parse(IsNotNumber().Replace(currentLine[..index], String.Empty));
                    }
                    else
                    {
                        currentQuery += currentLine + Environment.NewLine;
                    }
                }
                else if(questionNumber != -1)
                {
                    currentQuery += currentLine + Environment.NewLine;
                }
            }

            if (questionNumber != -1)
            {
                queries.Add(new QueryWrapper(databaseSelected, currentQuery, additionalAttributes, questionNumber, points));

                // Did the last query end in a semi-colon?
                if (queries[^1].Query.TrimEnd().EndsWith(';') == false)
                {
                    queries[^1].AppendLineToErrorMessage("Query did not end with a semicolon.");
                }
            }

            return queries.Where(q => String.IsNullOrWhiteSpace(q.Query) == false)
                .OrderBy(x => x.ProblemNumber).ToList();
        }
        
        private static bool IsQueryEmpty(String query)
        {
            return String.IsNullOrWhiteSpace(query.Trim()
                       .Replace(Environment.NewLine, String.Empty)
                       .Replace("\n", String.Empty))
                    || query.Trim().Equals(";", StringComparison.OrdinalIgnoreCase);
        }
    }
}
