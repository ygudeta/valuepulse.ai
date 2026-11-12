using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Models.Graph.Base
{
     
    public class EdgeDefinitionLocal
    {
        /// <summary>
        /// The name of the edge collection.
        /// </summary>
        public string Collection { get; set; }

        /// <summary>
        /// Vertex collection(s) this edge starts from.
        /// </summary>
        public List<string> From { get; set; }

        /// <summary>
        /// Vertex collection(s) this edge points to.
        /// </summary>
        public List<string> To { get; set; }

        public EdgeDefinitionLocal(string collection, List<string> from, List<string> to)
        {
            Collection = collection;
            From = from ?? new List<string>();
            To = to ?? new List<string>();
        }

        /// <summary>
        /// Converts this to the official PostEdgeDefinitionBody used by ArangoDBNetStandard.
        /// </summary>
        public PostEdgeDefinitionBody ToPostEdgeDefinitionBody()
        {
            return new PostEdgeDefinitionBody
            {
                Collection = Collection,
                From = From.ToArray(),
                To = To.ToArray()
            };
        }
    }

}
