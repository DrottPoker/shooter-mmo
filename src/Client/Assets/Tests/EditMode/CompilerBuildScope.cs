using Mmorpg.WorldData.Editor;
using NUnit.Framework;

namespace Mmorpg.Client.Tests.EditMode
{
    [SetUpFixture]
    public sealed class CompilerBuildScope
    {
        private ContentCompilerProcessRunner.BuildScope builds;

        [OneTimeSetUp]
        public void StartRun()
        {
            builds = new ContentCompilerProcessRunner.BuildScope();
        }

        [OneTimeTearDown]
        public void EndRun()
        {
            builds?.Dispose();
        }
    }
}
