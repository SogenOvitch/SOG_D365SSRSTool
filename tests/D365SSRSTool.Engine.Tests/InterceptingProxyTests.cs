using System;
using System.Collections.Generic;
using D365SSRSTool.Engine.Metadata;
using Xunit;

namespace D365SSRSTool.Engine.Tests
{
    public class InterceptingProxyTests
    {
        public interface INames
        {
            string First { get; }

            bool TryGet(string key, out string name);

            string Fail();
        }

        public interface ICounted
        {
            int Count { get; }
        }

        private sealed class Names : INames, ICounted
        {
            public string First => "one";

            public int Count => 3;

            public bool TryGet(string key, out string name)
            {
                name = key + "!";
                return true;
            }

            public string Fail() => throw new KeyNotFoundException("no such name");
        }

        private static INames Over(InterceptingProxy.Interceptor interceptor) => InterceptingProxy.Create<INames>(new Names(), interceptor);

        [Fact]
        public void An_answer_can_be_replaced_and_the_others_left_to_the_target()
        {
            INames names = Over((method, arguments, next) => method.Name == "get_First" ? "other" : next());

            Assert.Equal("other", names.First);
            Assert.True(names.TryGet("a", out string name));
            Assert.Equal("a!", name);
        }

        [Fact]
        public void The_target_s_own_exception_comes_out()
        {
            INames names = Over((method, arguments, next) => next());

            Assert.Equal("no such name", Assert.Throws<KeyNotFoundException>(() => names.Fail()).Message);
        }

        [Fact]
        public void The_target_s_other_interfaces_are_seen()
        {
            INames names = Over((method, arguments, next) => next());

            Assert.Equal(3, Assert.IsAssignableFrom<ICounted>(names).Count);
            Assert.False(names is IDisposable);
        }
    }
}
