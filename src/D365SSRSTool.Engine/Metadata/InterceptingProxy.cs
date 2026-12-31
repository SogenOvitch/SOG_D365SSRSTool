using System;
using System.Reflection;
using System.Runtime.Remoting;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// An interface of the F&amp;O tools answered by an existing object, with a say on each answer. A proxy rather than a
    /// class: these interfaces are large, some are internal, and their members differ between versions of the tools.
    /// </summary>
    internal sealed class InterceptingProxy : RealProxy, IRemotingTypeInfo
    {
        /// <summary>Makes the call with <c>next</c>, or answers in its place.</summary>
        public delegate object Interceptor(MethodInfo method, object[] arguments, Func<object> next);

        private readonly object _target;
        private readonly Interceptor _interceptor;

        private InterceptingProxy(Type contract, object target, Interceptor interceptor) : base(contract)
        {
            _target = target;
            _interceptor = interceptor;
        }

        public static object Create(Type contract, object target, Interceptor interceptor)
        {
            return new InterceptingProxy(contract, target, interceptor).GetTransparentProxy();
        }

        public static T Create<T>(T target, Interceptor interceptor) where T : class
        {
            return (T)Create(typeof(T), target, interceptor);
        }

        /// <summary>The tools ask some objects for a second interface, to share a cache for example: the target's are seen.</summary>
        public bool CanCastTo(Type fromType, object o) => fromType.IsInstanceOfType(_target);

        public string TypeName { get; set; }


        public override IMessage Invoke(IMessage message)
        {
            var call = (IMethodCallMessage)message;
            object[] arguments = call.Args;   // a copy: the out arguments come back in it
            try
            {
                object result = _interceptor((MethodInfo)call.MethodBase, arguments, () => call.MethodBase.Invoke(_target, arguments));
                return new ReturnMessage(result, arguments, arguments.Length, call.LogicalCallContext, call);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                return new ReturnMessage(ex.InnerException, call);
            }
            catch (Exception ex)
            {
                return new ReturnMessage(ex, call);
            }
        }
    }
}
