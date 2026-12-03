namespace TheDiscDb.Web.Data;

using Microsoft.AspNetCore.Identity;
using System;

public class TheDiscDbUser : IdentityUser
{
    [System.Text.Json.Serialization.JsonIgnore, HotChocolate.GraphQLIgnore]
    public ContributorExperienceOverride ExperienceOverride { get; set; }
    [System.Text.Json.Serialization.JsonIgnore, HotChocolate.GraphQLIgnore]
    public DateTimeOffset? EstablishedAt { get; set; }
    [System.Text.Json.Serialization.JsonIgnore, HotChocolate.GraphQLIgnore]
    public bool IsTrustedContributor { get; set; }
}

public enum ContributorExperienceOverride { Automatic, Beginner, Established }