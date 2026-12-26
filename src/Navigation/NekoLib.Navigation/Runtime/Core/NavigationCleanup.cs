using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;

namespace NekoLib.Navigation.Runtime.Core
{
    // Preserve the first stack and every secondary failure. A single failure keeps its type.
    internal sealed class NavigationCleanup
    {
        private readonly List<Exception> _errors = new List<Exception>();

        internal void Record(Exception? error)
        {
            // Flatten depth first. AggregateException.Flatten moves later siblings ahead
            // of earlier nested failures, obscuring the order of the cleanup stages.
            if (error is AggregateException aggregate && aggregate.InnerExceptions.Count != 0)
            {
                foreach (var inner in aggregate.InnerExceptions) Record(inner);
            }
            else if (error != null)
                _errors.Add(error);
        }
        internal bool Succeeded => _errors.Count == 0;

        internal void Attempt(Action action)
        {
            try { action(); }
            catch (Exception error) { Record(error); }
        }

        internal Exception? Failure => _errors.Count switch
        {
            0 => null,
            1 => _errors[0],
            _ => new AggregateException("One or more navigation resources failed to close.", _errors)
        };

        internal void ThrowIfFailed()
        {
            var error = Failure;
            if (error != null)
                ExceptionDispatchInfo.Capture(error).Throw();
        }

        internal void ThrowIfRollbackFailed(Exception startupError)
        {
            var failure = Failure;
            if (failure != null)
                throw new NavigationRollbackException(startupError, failure);
        }
    }

    // Marks incomplete acquisition cleanup, even if the component never returned a handle.
    internal sealed class NavigationRollbackException : AggregateException
    {
        internal NavigationRollbackException(Exception startupError, Exception cleanupError)
            : base("Navigation startup and rollback both failed.", startupError, cleanupError) { }
    }
}
