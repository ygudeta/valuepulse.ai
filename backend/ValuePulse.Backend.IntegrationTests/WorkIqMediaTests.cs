using System;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.AspNetCore.Mvc.Controllers;
using ValuePulse.Backend.API.Controllers;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Services.WorkIq;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests
{
    /// <summary>WorkIQ media: the content types media files are served with, and the byte-range answers the content endpoint gives.</summary>
    public class WorkIqMediaTests
    {
        [Theory] // A9
        [InlineData("journey.mp4", "video/mp4")]
        [InlineData("clip.WEBM", "video/webm")]
        [InlineData("clip.mov", "video/quicktime")]
        [InlineData("voice.mp3", "audio/mpeg")]
        [InlineData("voice.wav", "audio/wav")]
        [InlineData("voice.m4a", "audio/mp4")]
        [InlineData("anim.gif", "image/gif")]
        [InlineData("pic.svg", "image/svg+xml")]
        [InlineData("pic.png", "image/png")]
        [InlineData("pic.jpeg", "image/jpeg")]
        [InlineData("pic.webp", "image/webp")]
        [InlineData("notes.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
        [InlineData("unknown.xyz", "application/octet-stream")]
        public void Media_files_get_their_own_content_type(string name, string type) =>
            WorkIqService.ContentTypeOf(name).Should().Be(type);

        [Fact]
        public void Media_files_stay_in_the_other_kind_so_the_list_filters_do_not_change() =>
            WorkIqService.KindOf("journey.mp4").Should().Be("other");

        /// <summary>A service whose file is a fixed byte array, or that refuses the person; records whether the read counted as an open.</summary>
        private sealed class FakeService : WorkIqService
        {
            private readonly byte[] _data; private readonly int _refuse;
            public bool? MarkedOpened;
            public FakeService(byte[] data, int refuse = 0) : base(null!, null!, null!, null!) { _data = data; _refuse = refuse; }
            public override Task<(Stream Content, string Name, string ContentType)> ReadAsync(long companyId, long userId, Guid id, CancellationToken ct, bool markOpened = true)
            {
                MarkedOpened = markOpened;
                if (_refuse != 0) throw new WorkIqException(_refuse, "No access to this file.");
                return Task.FromResult<(Stream, string, string)>((new MemoryStream(_data), "journey.mp4", "video/mp4"));
            }
        }

        private sealed class Who : ValuePulse.Backend.API.Services.Auth.ICurrentUserContext
        {
            public long UserId => 13; public long CompanyId => 1; public long RoleId => 1;
        }

        /// <summary>Calls the real content endpoint (WorkIqController.Content) and runs its result, as the server would.</summary>
        private static async Task<(int Status, byte[] Body, IHeaderDictionary Headers, FakeService Svc)> Serve(byte[] data, string? range, int refuse = 0, bool thumb = false)
        {
            var services = new ServiceCollection().AddLogging().AddMvcCore().Services.BuildServiceProvider();
            var ctx = new DefaultHttpContext { RequestServices = services };
            ctx.Request.Method = "GET";
            if (range != null) ctx.Request.Headers.Range = range;
            ctx.Response.Body = new MemoryStream();
            var svc = new FakeService(data, refuse);
            var controller = new WorkIqController(svc, null!, null!, null!, null!, null!, new Who(), null!)
            {
                ControllerContext = new ControllerContext(new ActionContext(ctx, new RouteData(), new ControllerActionDescriptor())),
            };
            var result = await controller.Content(Guid.NewGuid(), CancellationToken.None, thumb);
            await result.ExecuteResultAsync(controller.ControllerContext);
            return (ctx.Response.StatusCode, ((MemoryStream)ctx.Response.Body).ToArray(), ctx.Response.Headers, svc);
        }

        private static readonly byte[] Video = Enumerable.Range(0, 1000).Select(i => (byte)(i % 251)).ToArray();

        [Fact] // A9, A21
        public async Task A_range_request_answers_206_with_exactly_those_bytes()
        {
            var (status, body, headers, _) = await Serve(Video, "bytes=0-99");
            status.Should().Be(206);
            body.Should().HaveCount(100);
            body.Should().Equal(Video.Take(100));
            headers.ContentRange.ToString().Should().Be("bytes 0-99/1000");
            headers.AcceptRanges.ToString().Should().Be("bytes");
        }

        [Fact] // A10
        public async Task A_seek_asks_for_a_range_that_does_not_start_at_zero()
        {
            var (status, body, headers, _) = await Serve(Video, "bytes=500-");
            status.Should().Be(206);
            body.Should().Equal(Video.Skip(500));
            headers.ContentRange.ToString().Should().Be("bytes 500-999/1000");
        }

        [Fact] // A9, A21
        public async Task No_range_header_still_answers_200_with_the_whole_file()
        {
            var (status, body, headers, _) = await Serve(Video, null);
            status.Should().Be(200);
            body.Should().Equal(Video);
            headers.AcceptRanges.ToString().Should().Be("bytes");
        }

        [Fact] // A21
        public async Task A_range_past_the_end_answers_416()
        {
            var (status, body, _, _) = await Serve(Video, "bytes=5000-6000");
            status.Should().Be(416);
            body.Should().BeEmpty();
        }

        [Theory] // A11, A21: the same refusal with and without a Range header, and no bytes
        [InlineData(403, null)]
        [InlineData(403, "bytes=0-99")]
        [InlineData(404, null)]
        [InlineData(404, "bytes=0-99")]
        public async Task A_person_without_access_gets_the_refusal_and_no_bytes(int refuse, string? range)
        {
            var (status, body, headers, _) = await Serve(Video, range, refuse);
            status.Should().Be(refuse);
            headers.ContainsKey("Content-Range").Should().BeFalse();
            System.Text.Encoding.UTF8.GetString(body).Should().Contain("No access");
            body.Length.Should().BeLessThan(200);
        }

        private sealed class AsUser : ValuePulse.Backend.API.Services.Auth.ICurrentUserContext
        {
            public AsUser(long id) { UserId = id; }
            public long UserId { get; } public long CompanyId => 1; public long RoleId => 1;
        }

        /// <summary>The real WorkIqService (real AccessAsync) over an in-memory database holding one private video owned by user 1.</summary>
        private static (WorkIqService Svc, Guid FileId) RealService(bool trashed = false)
        {
            var db = new ValuePulse.Backend.Repository.AppDbContext(new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<ValuePulse.Backend.Repository.AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var id = Guid.NewGuid();
            db.WorkIqFiles.Add(new ValuePulse.Backend.Models.DB.WorkIqFileDb
            {
                Id = id, CompanyId = 1, OwnerUserId = 1, Name = "factory-test-journey.mp4", Kind = "other", ContentType = "video/mp4",
                StorageKey = "k", StorageProvider = "local", Version = 1, TrashedAt = trashed ? DateTime.UtcNow : null,
            });
            db.SaveChanges();
            return (new WorkIqService(db, null!, null!, null!), id);
        }

        /// <summary>Runs the real controller and the real service as another person.</summary>
        private static async Task<(int Status, byte[] Body, IHeaderDictionary Headers)> ServeReal(WorkIqService svc, Guid file, long userId, string? range)
        {
            var services = new ServiceCollection().AddLogging().AddMvcCore().Services.BuildServiceProvider();
            var ctx = new DefaultHttpContext { RequestServices = services };
            ctx.Request.Method = "GET";
            if (range != null) ctx.Request.Headers.Range = range;
            ctx.Response.Body = new MemoryStream();
            var controller = new WorkIqController(svc, null!, null!, null!, null!, null!, new AsUser(userId), null!)
            {
                ControllerContext = new ControllerContext(new ActionContext(ctx, new RouteData(), new ControllerActionDescriptor())),
            };
            var result = await controller.Content(file, CancellationToken.None, false);
            await result.ExecuteResultAsync(controller.ControllerContext);
            return (ctx.Response.StatusCode, ((MemoryStream)ctx.Response.Body).ToArray(), ctx.Response.Headers);
        }

        [Theory] // A11, A21: the real access check; a person with no share on a private file is refused (404: its existence is not revealed), full and ranged
        [InlineData(null)]
        [InlineData("bytes=0-99")]
        public async Task A_person_with_no_share_gets_404_and_no_bytes_from_the_real_access_check(string? range)
        {
            var (svc, id) = RealService();
            var (status, body, headers) = await ServeReal(svc, id, userId: 13, range);
            status.Should().Be(404);
            headers.ContainsKey("Content-Range").Should().BeFalse();
            body.Length.Should().BeLessThan(200);
        }

        [Fact] // A11: a file in the trash is only its owner's
        public async Task A_shared_file_in_the_trash_is_refused_to_a_viewer_by_the_real_access_check()
        {
            var (svc, id) = RealService(trashed: true);
            (await ServeReal(svc, id, 13, "bytes=0-99")).Status.Should().Be(404);
        }

        [Fact] // security: media is never sniffed and runs sandboxed
        public async Task The_content_endpoint_sets_nosniff_and_a_sandbox()
        {
            var (_, _, headers, _) = await Serve(Video, null);
            headers["X-Content-Type-Options"].ToString().Should().Be("nosniff");
            headers["Content-Security-Policy"].ToString().Should().StartWith("sandbox");
        }

        [Fact] // a thumbnail in a list does not count as opening the file
        public async Task A_list_thumbnail_read_does_not_mark_the_file_opened_but_a_normal_read_does()
        {
            (await Serve(Video, "bytes=0-1", 0, thumb: true)).Svc.MarkedOpened.Should().BeFalse();
            (await Serve(Video, "bytes=0-1")).Svc.MarkedOpened.Should().BeTrue();
        }
    }
}
