namespace SmartGrader.Utils
{
    public class QueryWrapper
    {
        public class QueryBuilder
        {
            private readonly QueryWrapper _queryWrapper = new QueryWrapper();

            public bool Editing { get; set; } = false;

            public String Database
            {
                get => _queryWrapper.Database;
                set => _queryWrapper.Database = value;
            }

            public int ProblemNumber
            {
                get => _queryWrapper.ProblemNumber;
                set => _queryWrapper.ProblemNumber = value;
            }

            public String Query
            {
                get => _queryWrapper.Query;
                set => _queryWrapper.Query = value;
            }

            public List<String>? AdditionalAttributes
            {
                get => _queryWrapper.AdditionalAttributes;
                set => _queryWrapper.AdditionalAttributes = value;
            }

            public float Points
            {
                get => _queryWrapper.Points;
                set => _queryWrapper.Points = value;
            }

            public QueryBuilder() { }
            public QueryBuilder(QueryWrapper queryWrapper)
            {
                this.Database = queryWrapper.Database;
                this.ProblemNumber = queryWrapper.ProblemNumber;
                this.Query = queryWrapper.Query;
                this.AdditionalAttributes = queryWrapper.AdditionalAttributes;
                this.Points = queryWrapper.Points;
            }

            public QueryWrapper Build()
            {
                return _queryWrapper;
            }
        }

        public String Database { get; private set; } = String.Empty;
        public int ProblemNumber { get; set; } = 0;
        public String Query { get; private set; } = String.Empty;
        public List<String>? AdditionalAttributes { get; private set; }
        public List<int> DisparityLines { get; set; } = [];
        public String ErrorMessage { get; private set; } = String.Empty;
        public float Points { get; set; } = 1;

        private QueryWrapper() { }
        
        public QueryWrapper(String database, String query, List<String>? additionalAttributes = null, int queryNumber = 0, int points = 1)
        {
            Database = database;
            ProblemNumber = queryNumber;
            Query = query;
            Points = points;

            while (Query.EndsWith(Environment.NewLine))
            {
                Query = Query[..^Environment.NewLine.Length];
            }
            while (Query.EndsWith('\n'))
            {
                Query = Query[..^1];
            }
            while (Query.StartsWith(Environment.NewLine))
            {
                Query = Query[Environment.NewLine.Length..];
            }
            while (Query.StartsWith('\n'))
            {
                Query = Query[1..];
            }

            AdditionalAttributes = additionalAttributes;
        }
        
        public void AppendLineToQuery(String line)
        {
            if(String.IsNullOrWhiteSpace(Query) == false)
            {
                Query += Environment.NewLine;
            }

            Query += line;
        }

        public void AppendLineToErrorMessage(String message)
        {
            if(String.IsNullOrWhiteSpace(ErrorMessage) == false)
            {
                ErrorMessage += Environment.NewLine;
            }

            ErrorMessage += message;
        }

        public void AppendAttribute(String attribute)
        {
            AdditionalAttributes ??= [];
            AdditionalAttributes.Add(attribute);
        }

        public override String ToString()
        {
            return $"{Database} | {Query.Replace(Environment.NewLine, " ")}";
        }
    }
}
